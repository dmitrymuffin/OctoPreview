using System;
using System.Collections.Generic;
using System.Linq;
using OctoPreview.ClientSettings;

namespace OctoPreview.Config;

public sealed partial class AppConfig
{
    private const string AccountPrefix = "account:";

    /// <summary>Explicit links made in the group editor, including accounts named locally.</summary>
    public Dictionary<string, string> PilotAccounts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> AccountNames { get; set; } = new(StringComparer.Ordinal);
    public HashSet<string> UnlinkedAccountPilots { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> DeletedAccounts { get; set; } = new(StringComparer.Ordinal);

    internal Func<string, long?>? CharacterId { get; set; }
    internal Func<string, bool>? AccountLayoutAvailable { get; set; }

    internal static bool IsAccount(string key) => key.StartsWith(AccountPrefix, StringComparison.Ordinal);

    internal static string NewAccount() => AccountPrefix + "local:" + Guid.NewGuid().ToString("N");

    // ---- remembering the answers for one pass ------------------------------------

    private Dictionary<string, string?>? _accountKeys;
    private int _accountKeysThread;

    /// <summary>
    /// Until disposed, every pilot's account is worked out once and remembered.
    ///
    /// 02.12, a tester: the previews page asks whose account a pilot is on a few
    /// thousand times a second - every account's pilots, every pilot's account,
    /// for the library and the tree, to see whether anything changed - and each
    /// answer weighs every pair of pilots ever seen in the game together
    /// (244 of them on his desk, a handful on the owner's). It took the window
    /// thread 100 ms a second here and 300-500 ms on his machine, and a click or
    /// a key that came in meanwhile waited for it. Nothing changes an account
    /// while one pass reads them, so one pass asks each pilot once. Only the
    /// thread that opened it is answered from it; a nested call is part of the
    /// outer pass; linking, unlinking or deleting here forgets what was learnt.
    /// </summary>
    internal IDisposable RememberAccounts()
    {
        if (_accountKeys is not null) return Remembering.Nothing;
        _accountKeys = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        _accountKeysThread = Environment.CurrentManagedThreadId;
        return new Remembering(this);
    }

    private sealed class Remembering(AppConfig? config) : IDisposable
    {
        public static readonly Remembering Nothing = new(null);
        public void Dispose()
        {
            if (config is not null) config._accountKeys = null;
        }
    }

    internal string? AccountKey(string pilot)
    {
        var remembered = _accountKeys;
        if (remembered is null || _accountKeysThread != Environment.CurrentManagedThreadId) return WorkOutAccountKey(pilot);
        if (remembered.TryGetValue(pilot, out var known)) return known;
        return remembered[pilot] = WorkOutAccountKey(pilot);
    }

    private string? WorkOutAccountKey(string pilot)
    {
        if (pilot.Length == 0 || IsAccount(pilot) || UnlinkedAccountPilots.Contains(pilot)) return null;
        if (PilotAccounts.TryGetValue(pilot, out var linked)) return linked;

        var id = CharacterId?.Invoke(pilot);
        if (id is null)
        {
            foreach (var (key, name) in ClientSettings.Names)
                if (string.Equals(pilot, name, StringComparison.OrdinalIgnoreCase) && long.TryParse(key, out var known))
                {
                    id = known;
                    break;
                }
        }
        if (id is not { } character) return null;
        var match = AccountEvidence.Resolve(ClientSettings, character);
        if (match.Account is not { } account || (match.Source != AccountSource.Said && match.Times < 3)) return null;
        var keyOfAccount = AccountPrefix + account;
        return DeletedAccounts.Contains(keyOfAccount) ? null : keyOfAccount;
    }

    internal IEnumerable<string> KnownAccountPilots() => KnownCharacters.Concat(PilotAccounts.Keys)
        .Concat(ClientSettings.Names.Values)
        .Concat(CharacterGroups.SelectMany(group => group.Members).Where(member => !IsAccount(member)))
        .Distinct(StringComparer.OrdinalIgnoreCase);

    internal IEnumerable<string> AccountPilots(string account) => KnownAccountPilots()
        .Where(pilot => AccountKey(pilot) == account);

    internal IEnumerable<string> Accounts() => AccountNames.Keys
        .Concat(KnownAccountPilots().Select(AccountKey).OfType<string>())
        .Concat(CharacterGroups.SelectMany(g => g.Members).Where(IsAccount))
        .Distinct(StringComparer.Ordinal);

    /// <summary>
    /// Links a pilot to an account. A group that holds both the account and the
    /// pilot now holds the pilot twice over - the account already brings them -
    /// so the pilot's own line goes.
    /// </summary>
    internal void AssignPilotToAccount(string pilot, string account)
    {
        if (AccountKey(pilot) is { } previous && previous != account) KeepAccountIfEmpty(previous, pilot);
        _accountKeys?.Clear();
        UnlinkedAccountPilots.Remove(pilot);
        PilotAccounts[pilot] = account;
        if (Placements.TryGetValue(pilot, out var place) && (place.Positioned || place.Scale.HasValue))
            SeedAccountPlacement(account, place);
        foreach (var group in CharacterGroups.Where(g => g.Holds(pilot) && g.Holds(account)))
            ConvertMembers(group, member => string.Equals(member, pilot, StringComparison.OrdinalIgnoreCase) ? Array.Empty<string>() : new[] { member });
    }

    /// <summary>Takes a pilot off their account. A group that held the account keeps the pilot too, beside it.</summary>
    internal void UnlinkPilotFromAccount(string pilot)
    {
        if (AccountKey(pilot) is not { } account) return;
        KeepAccountIfEmpty(account, pilot);
        _accountKeys?.Clear();
        PilotAccounts.Remove(pilot);
        UnlinkedAccountPilots.Add(pilot);
        foreach (var group in CharacterGroups.Where(g => g.Holds(account)))
            ConvertMembers(group, member => member == account ? new[] { member, pilot } : new[] { member });
    }

    /// <summary>
    /// Forgets a pilot (owner 13.12): out of the remembered pilots, out of
    /// every group - the line of their own, with its skip and its key - and
    /// off their account. It used to take them out of the remembered list
    /// alone, so a pilot in a group or on an account stayed on the page as if
    /// nothing had been pressed.
    ///
    /// What is kept: the place and look of their preview, so that a pilot who
    /// logs in again has their preview where it stood. They come back as a
    /// pilot nobody has placed - on no account until the player says so.
    /// An account they were the last pilot of stays, as it does when the last
    /// pilot is taken off it by hand.
    /// </summary>
    internal void ForgetPilot(string pilot)
    {
        if (pilot.Length == 0 || IsAccount(pilot)) return;

        if (AccountKey(pilot) is { } account) KeepAccountIfEmpty(account, pilot);
        _accountKeys?.Clear();
        PilotAccounts.Remove(pilot);
        UnlinkedAccountPilots.Add(pilot);

        foreach (var group in CharacterGroups)
        {
            group.Drop(pilot);
            group.Benched.RemoveAll(m => string.Equals(m, pilot, StringComparison.OrdinalIgnoreCase));
        }
        KnownCharacters.RemoveAll(name => string.Equals(name, pilot, StringComparison.OrdinalIgnoreCase));

        // Whoever the hot group had muted elsewhere on this pilot's account is given back.
        ReconcileHotGroup();
    }

    private void KeepAccountIfEmpty(string account, string departing)
    {
        if (!AccountNames.ContainsKey(account) &&
            !AccountPilots(account).Any(pilot => !string.Equals(pilot, departing, StringComparison.OrdinalIgnoreCase)))
            AccountNames[account] = departing;
    }

    internal void DeleteAccount(string account)
    {
        var pilots = AccountPilots(account).ToArray();
        _accountKeys?.Clear();
        foreach (var pilot in pilots)
        {
            PilotAccounts.Remove(pilot);
            UnlinkedAccountPilots.Add(pilot);
        }
        DeletedAccounts.Add(account);
        AccountNames.Remove(account);
        foreach (var profile in Profiles) profile.AccountPlacements.Remove(account);
        foreach (var group in CharacterGroups.Where(g => g.Holds(account)))
            ConvertMembers(group, member => member == account ? pilots : new[] { member });
    }

    /// <summary>
    /// What stands for a pilot in a group: the pilot, or their account when the
    /// group holds the account. A group holds pilots and accounts side by side
    /// (owner, 16.11) - there is no mode to a group any more.
    /// </summary>
    internal string MemberKey(HotkeyGroup group, string pilot) =>
        !IsAccount(pilot) && !group.Holds(pilot) && AccountKey(pilot) is { } account && group.Holds(account) ? account : pilot;

    internal bool HoldsPilot(HotkeyGroup group, string pilot) => group.Holds(MemberKey(group, pilot));

    /// <summary>The account whose preview settings a pilot wears: theirs, while it stands in a group in force.</summary>
    internal string? SharedPlacementKey(string pilot)
    {
        if (IsAccount(pilot)) return null;
        return AccountKey(pilot) is { } account &&
            CharacterGroups.Any(g => g.Enabled && Active.Uses(g) && g.Holds(account)) &&
            AccountLayoutAvailable?.Invoke(account) != false ? account : null;
    }

    internal PreviewPlacement? SavedGeometry(string pilot)
    {
        if (IsAccount(pilot)) return Active.AccountPlacements.GetValueOrDefault(pilot);
        if (PositionAccount(pilot) is { } account) return Active.AccountPlacements.GetValueOrDefault(account);
        return Placements.GetValueOrDefault(pilot);
    }

    internal string? PositionAccount(string pilot) =>
        Placements.GetValueOrDefault(pilot)?.OverrideAccountPosition == true ? null : SharedPlacementKey(pilot);

    internal string? ScaleAccount(string pilot) =>
        Placements.GetValueOrDefault(pilot)?.OverrideAccountScale == true ? null : SharedPlacementKey(pilot);

    /// <summary>
    /// Who of these would go into the group: not those it holds, and not a pilot
    /// whose account it holds or is coming with them. Asked before a drop, to
    /// show a place only where somebody will take it.
    /// </summary>
    internal List<string> Joining(HotkeyGroup group, IReadOnlyList<string> keys)
    {
        var coming = keys.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var accounts = coming.Where(IsAccount).ToHashSet(StringComparer.Ordinal);
        coming.RemoveAll(key => !IsAccount(key) && AccountKey(key) is { } account && (accounts.Contains(account) || group.Holds(account)));
        coming.RemoveAll(group.Holds);
        return coming;
    }

    /// <summary>
    /// Puts pilots and accounts into a group at a place, each as what it is: an
    /// account as the account, a pilot as the pilot. Never one window twice:
    /// a pilot whose account is in the group (or coming with them) stays out,
    /// and an account takes the place, key and skip of its pilots already there.
    /// </summary>
    /// <returns>Who is in the group now that was not, accounts that replaced pilots included.</returns>
    internal IReadOnlyList<string> JoinMembers(HotkeyGroup group, IReadOnlyList<string> keys, int at)
    {
        var coming = Joining(group, keys);

        var joined = new List<string>();
        var adding = new List<string>();
        foreach (var key in coming)
        {
            var own = IsAccount(key)
                ? group.Members.Where(m => !IsAccount(m) && AccountKey(m) == key).ToList()
                : new List<string>();
            if (own.Count == 0) { adding.Add(key); continue; }

            // The account steps into its first pilot's place, with that pilot's key and skip.
            var place = group.Members.FindIndex(m => string.Equals(m, own[0], StringComparison.OrdinalIgnoreCase));
            var hotkey = own.Select(group.HotkeyFor).FirstOrDefault(k => k is not null);
            var skipped = group.IsSkipped(own[0]) && !group.AutoSkipped.Contains(own[0], StringComparer.OrdinalIgnoreCase);
            foreach (var pilot in own)
            {
                if (group.Members.FindIndex(m => string.Equals(m, pilot, StringComparison.OrdinalIgnoreCase)) < at) at--;
                group.Members.RemoveAll(m => string.Equals(m, pilot, StringComparison.OrdinalIgnoreCase));
                group.SetSkipped(pilot, false);
                group.AutoSkipped.RemoveAll(m => string.Equals(m, pilot, StringComparison.OrdinalIgnoreCase));
                group.SetHotkey(pilot, null);
            }
            group.Members.Insert(Math.Clamp(place, 0, group.Members.Count), key);
            if (place < at) at++;
            if (hotkey is not null) group.SetHotkey(key, hotkey);
            if (skipped) group.SetSkipped(key, true);
            joined.Add(key);
        }
        group.Members.InsertRange(Math.Clamp(at, 0, group.Members.Count), adding);
        foreach (var key in adding) group.SetSkipped(key, false);
        joined.AddRange(adding);
        return joined;
    }

    private void ConvertMembers(HotkeyGroup group, Func<string, IEnumerable<string>> map)
    {
        var members = new List<string>();
        var skipped = new List<string>();
        var keys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var old in group.Members)
        {
            var assigned = false;
            foreach (var member in map(old))
            {
                if (!seen.Add(member)) continue;
                members.Add(member);
                var settings = IsAccount(member) && group.Holds(member) ? member : old;
                if (group.IsSkipped(settings) && !group.AutoSkipped.Contains(settings, StringComparer.OrdinalIgnoreCase)) skipped.Add(member);
                if (!assigned && group.HotkeyFor(settings) is { } key)
                {
                    keys[member] = key;
                    assigned = IsAccount(old);
                }
            }
        }
        group.Members = members;
        group.Skipped = skipped;
        group.MemberHotkeys = keys;
        group.AutoSkipped.Clear();
        ApplyHotGroupBench(group, members);
    }

    internal void SeedAccountPlacement(string account, PreviewPlacement from)
    {
        Active.AccountPlacements.TryAdd(account, new PreviewPlacement
        {
            Left = from.Left, Top = from.Top, Positioned = from.Positioned, Scale = from.Scale,
        });
    }
}
