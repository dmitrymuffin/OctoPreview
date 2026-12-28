using System;
using System.Collections.Generic;
using System.Linq;
using OctoPreview.Config;

namespace OctoPreview.ClientSettings;

/// <summary>How the tool knows which account a pilot is on.</summary>
public enum AccountSource
{
    /// <summary>It does not.</summary>
    Unknown,

    /// <summary>Worked out from when the game saved the two files together.</summary>
    Learnt,

    /// <summary>The player said so. Outranks everything.</summary>
    Said,
}

/// <param name="Account">The account id, when there is an answer.</param>
/// <param name="Times">How many times the pair was seen saved together; zero when said or unknown.</param>
public readonly record struct AccountAnswer(long? Account, AccountSource Source, int Times);

/// <summary>
/// Which account a pilot is on, worked out rather than asked.
///
/// Nothing in the game's settings says it: the character's file does not name
/// the account, the account's file does not list its characters (their names
/// turn up in it, but so do the names of everyone in the player's chat
/// channels). What there is, is the clock. A client that leaves writes its
/// character's file and its account's file within a second or two of each
/// other, so two files saved together are one pilot and their account.
///
/// One such sighting is a guess - five clients closed at once save ten files
/// in the same few seconds. So sightings are pooled: every settings profile of
/// every installation on the machine is one more witness, the tool looks again
/// each time a client closes, and what it has seen is kept. On the owner's
/// machine the first look named eleven pilots, the busiest of them eleven
/// times over, with not one pilot pointing at two accounts.
///
/// The player's own word, given in the drop-down, outranks all of it.
/// </summary>
public static class AccountEvidence
{
    /// <summary>How close two saves have to be to be one client leaving.</summary>
    public static readonly TimeSpan SameSave = TimeSpan.FromSeconds(15);

    /// <summary>A profile holding one pilot and one account says it three times as loudly as a coincidence of clocks.</summary>
    private const int AloneWeight = 3;

    /// <summary>
    /// A pair the tool watched being written: one client's window went, and its
    /// pilot's file and one account file were saved by it and nothing else.
    /// Worth more than any number of guesses from the clock afterwards.
    /// </summary>
    private const int WatchedWeight = 5;

    /// <summary>How far from the moment a client's window went its pilot's file may be saved and still be that client's save.</summary>
    public static readonly TimeSpan AroundClose = TimeSpan.FromSeconds(60);

    /// <summary>
    /// The pairs one profile bears witness to: a character and an account that
    /// are each other's nearest save, within <see cref="SameSave"/>. "Each
    /// other's" is what keeps ten files saved together from pairing up wrongly.
    /// </summary>
    public static IEnumerable<(long Character, long Account, int Weight)> Pairs(SettingsProfile profile)
    {
        var characters = profile.Characters;
        var accounts = profile.Accounts;
        if (characters.Count == 0 || accounts.Count == 0) yield break;

        if (characters.Count == 1 && accounts.Count == 1)
        {
            yield return (characters[0].Id, accounts[0].Id, AloneWeight);
            yield break;
        }

        foreach (var character in characters)
        {
            var account = NearestSave(accounts, character.Modified);
            if (account is null) continue;
            var back = NearestSave(characters, account.Modified);
            if (back?.Id == character.Id) yield return (character.Id, account.Id, 1);
        }
    }

    /// <summary>
    /// Adds what the profiles show to what is already known. A save that has
    /// been counted is not counted again, so looking twice changes nothing.
    /// True when something new was learnt and the memory wants saving.
    /// </summary>
    public static bool Observe(ClientSettingsMemory memory, IReadOnlyList<SettingsProfile> profiles)
    {
        var learnt = false;

        foreach (var profile in profiles)
        {
            var saved = profile.Characters.ToDictionary(c => c.Id, c => c.Modified);

            foreach (var (character, account, weight) in Pairs(profile))
                learnt |= Count(memory, profile, character, saved[character], account, weight);
        }

        return learnt;
    }

    private static SettingsFile? NearestSave(IEnumerable<SettingsFile> files, DateTime saved)
    {
        var best = SameSave;
        var tied = false;
        SettingsFile? result = null;
        foreach (var file in files)
        {
            var gap = (file.Modified - saved).Duration();
            if (gap > best) continue;
            if (gap == best && result is not null)
            {
                tied = true;
                continue;
            }
            result = file;
            best = gap;
            tied = false;
        }
        return tied ? null : result;
    }

    /// <summary>
    /// What the tool saw itself: these clients' windows went at these moments.
    /// Only their pilots' files are paired, and only with account files saved
    /// beside them - not every file on the disk that happens to share a minute.
    /// One client gone alone gives one certain pair; a few gone together are
    /// paired nearest to nearest, as <see cref="Pairs"/> does. Run before
    /// <see cref="Observe"/>, so a save is counted at this weight and not again
    /// as a guess.
    /// </summary>
    public static bool ObserveClosed(ClientSettingsMemory memory, IReadOnlyList<SettingsProfile> profiles,
                                     IReadOnlyList<(long Character, DateTime Gone)> closed)
    {
        var learnt = false;
        if (closed.Count == 0) return false;

        foreach (var profile in profiles)
        {
            var characters = profile.Characters
                .Where(c => closed.Any(x => x.Character == c.Id && (c.Modified - x.Gone).Duration() <= AroundClose))
                .ToList();
            if (characters.Count == 0) continue;

            var accounts = profile.Accounts
                .Where(a => characters.Any(c => (a.Modified - c.Modified).Duration() <= SameSave))
                .ToList();
            if (accounts.Count == 0) continue;

            var weight = characters.Count == 1 && accounts.Count == 1 ? WatchedWeight : 2;
            foreach (var character in characters)
            {
                var account = NearestSave(accounts, character.Modified);
                if (account is null) continue;
                var back = NearestSave(characters, account.Modified);
                if (back?.Id != character.Id) continue;

                learnt |= Count(memory, profile, character.Id, character.Modified, account.Id, weight);
            }
        }

        return learnt;
    }

    /// <summary>One vote, once per save: the character's file, in this profile, as written at this moment.</summary>
    private static bool Count(ClientSettingsMemory memory, SettingsProfile profile, long character, DateTime saved, long account, int weight)
    {
        var sighting = $"{profile.Key}|{character}";
        var stamp = saved.Ticks.ToString();
        if (memory.Seen.TryGetValue(sighting, out var counted) && counted == stamp) return false;
        memory.Seen[sighting] = stamp;

        var key = character.ToString();
        if (!memory.Sightings.TryGetValue(key, out var votes))
            memory.Sightings[key] = votes = new Dictionary<string, int>();

        var to = account.ToString();
        votes[to] = votes.GetValueOrDefault(to) + weight;
        return true;
    }

    /// <summary>
    /// These pilots are in the game right now. An account plays one pilot at a
    /// time, so every two of them are two accounts - and a guess that puts two
    /// of them on one account is a wrong guess. True when a new pair was seen.
    /// </summary>
    public static bool SeenTogether(ClientSettingsMemory memory, IEnumerable<long> pilots)
    {
        var ids = pilots.Distinct().OrderBy(id => id).ToList();
        var learnt = false;
        for (var i = 0; i < ids.Count; i++)
            for (var j = i + 1; j < ids.Count; j++)
                learnt |= memory.Apart.Add($"{ids[i]}|{ids[j]}");
        return learnt;
    }

    /// <summary>Whether two pilots have been in the game at the same moment.</summary>
    public static bool WereTogether(ClientSettingsMemory memory, long a, long b) =>
        memory.Apart.Contains(a < b ? $"{a}|{b}" : $"{b}|{a}");

    /// <summary>
    /// The account a pilot is on. What the player said, else the account seen
    /// with the pilot at least twice as often as any other, else nothing. An
    /// account that a pilot seen in the game alongside this one is on is not a
    /// candidate: two pilots in the game at once are on two accounts.
    /// </summary>
    public static AccountAnswer Resolve(ClientSettingsMemory memory, long character) => Resolve(memory, character, company: true);

    private static AccountAnswer Resolve(ClientSettingsMemory memory, long character, bool company)
    {
        var key = character.ToString();

        if (memory.AccountOf.TryGetValue(key, out var said) && long.TryParse(said, out var chosen))
            return new AccountAnswer(chosen, AccountSource.Said, 0);

        if (memory.Sightings.TryGetValue(key, out var votes) && votes.Count > 0)
        {
            var ranked = votes.OrderByDescending(v => v.Value).ToList();
            if (company && memory.Apart.Count > 0)
                ranked = ranked.Where(v => !TakenByCompany(memory, character, v.Key)).ToList();
            if (ranked.Count == 0) return new AccountAnswer(null, AccountSource.Unknown, 0);
            var best = ranked[0];
            var next = ranked.Count > 1 ? ranked[1].Value : 0;

            if (best.Value >= 2 * next && long.TryParse(best.Key, out var learnt))
                return new AccountAnswer(learnt, AccountSource.Learnt, best.Value);
        }

        return new AccountAnswer(null, AccountSource.Unknown, 0);
    }

    /// <summary>
    /// Whether a pilot this one has been in the game with is on this account,
    /// as far as is known without this rule - one step deep, so two pilots that
    /// contradict each other both lose the guess rather than chase each other.
    /// </summary>
    private static bool TakenByCompany(ClientSettingsMemory memory, long character, string account)
    {
        foreach (var id in CompanyOf(memory.Apart, character))
            if (Resolve(memory, id, company: false).Account?.ToString() == account) return true;
        return false;
    }

    /// <summary>The pairs, by pilot, as they were when last read: the set they came from, and how many it held.</summary>
    private sealed record Company(HashSet<string> From, int Count, Dictionary<long, List<long>> ByPilot);

    private static Company? _company;

    private static readonly IReadOnlyList<long> Nobody = Array.Empty<long>();

    /// <summary>
    /// Everyone this pilot has been in the game with.
    ///
    /// 02.12: this used to walk every pair for every question, and the question
    /// is asked a few hundred times on a press of the roll and thousands of
    /// times a second by the previews page; with a tester's 244 pairs that was the
    /// window thread's whole spare time. The pairs are read into a list per
    /// pilot once, and again only when the set is another one or has grown -
    /// pairs are only ever added (<see cref="SeenTogether"/>), never taken out.
    /// </summary>
    private static IReadOnlyList<long> CompanyOf(HashSet<string> apart, long character)
    {
        var known = _company;
        if (known is null || !ReferenceEquals(known.From, apart) || known.Count != apart.Count)
        {
            var byPilot = new Dictionary<long, List<long>>();
            void Add(long pilot, long other)
            {
                if (!byPilot.TryGetValue(pilot, out var list)) byPilot[pilot] = list = new List<long>();
                list.Add(other);
            }
            foreach (var pair in apart)
            {
                var bar = pair.IndexOf('|');
                if (bar < 0 || !long.TryParse(pair.AsSpan(0, bar), out var a) || !long.TryParse(pair.AsSpan(bar + 1), out var b)) continue;
                Add(a, b);
                Add(b, a);
            }
            _company = known = new Company(apart, apart.Count, byPilot);
        }
        return known.ByPilot.TryGetValue(character, out var company) ? company : Nobody;
    }

    /// <summary>The pilots on an account, as far as is known.</summary>
    public static IEnumerable<long> PilotsOf(ClientSettingsMemory memory, long account, IEnumerable<long> among) =>
        among.Where(character => Resolve(memory, character).Account == account);
}
