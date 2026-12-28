using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using OctoPreview.Diagnostics;

namespace OctoPreview.Killmails;

/// <summary>When a pilot's killmails were last asked for, and what that covered.</summary>
/// <param name="Name">The pilot, as the logs name him.</param>
/// <param name="At">When zKillboard was last asked.</param>
/// <param name="FreshUntil">Until when it would give the same answer.</param>
/// <param name="From">Everything from this moment on has been read at least once.</param>
public sealed record PilotAsked(string Name, DateTime At, DateTime? FreshUntil, DateTime From);

/// <summary>
/// The killmails the tool has fetched, kept in one file beside the settings:
/// a killmail never changes, so it is asked for once. With them, the names of
/// the numbers in them, and when each of the player's pilots was last asked
/// about.
///
/// A cache and nothing more: losing the file costs one more press of the
/// wall's button. So a file that does not read is said (KIL-04) and started
/// over, not put aside like the settings.
/// </summary>
public sealed class KillStore
{
    /// <summary>Killmails older than this are dropped on the next save: the wall reaches thirty days back.</summary>
    public static readonly TimeSpan Keep = TimeSpan.FromDays(45);

    private sealed class File
    {
        public int Version { get; set; } = 1;
        public Dictionary<long, PilotAsked> Pilots { get; set; } = new();
        public Dictionary<long, string> Names { get; set; } = new();
        public List<Killmail> Kills { get; set; } = new();

        /// <summary>The live stream: the number of the next file, and when the one before it was read.</summary>
        public long Next { get; set; }
        public DateTime NextAt { get; set; }
    }

    /// <summary>Where the live stream stands.</summary>
    public sealed record StreamPlace(long Next, DateTime At);

    private readonly string _path;
    private readonly object _gate = new();
    private readonly Dictionary<long, Killmail> _kills = new();
    private readonly Dictionary<long, string> _names = new();
    private readonly Dictionary<long, PilotAsked> _pilots = new();

    private readonly object _writing = new();
    private StreamPlace? _place;

    private bool _read;

    /// <summary>Nothing is read here: the file is opened when the wall first asks for something.</summary>
    public KillStore(string path) => _path = path;

    /// <summary>Reads the file once, under the gate; none, or one that does not read, is an empty store.</summary>
    private void Read()
    {
        if (_read) return;
        _read = true;
        try
        {
            if (!System.IO.File.Exists(_path)) return;
            var file = JsonSerializer.Deserialize<File>(System.IO.File.ReadAllBytes(_path));
            if (file is null) return;
            foreach (var kill in file.Kills)
                if (kill is { Id: > 0, Victim: not null }) _kills[kill.Id] = kill;
            foreach (var (id, name) in file.Names) _names[id] = name;
            foreach (var (id, asked) in file.Pilots) _pilots[id] = asked;
            if (file.Next > 0) _place = new StreamPlace(file.Next, DateTime.SpecifyKind(file.NextAt, DateTimeKind.Utc));
            DevLog.Note("kills", $"kept killmails: {_kills.Count}, names {_names.Count}, pilots asked {_pilots.Count}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            Problems.KillsKept.Report(_path, ex);
        }
    }

    /// <summary>Every killmail kept, newest first.</summary>
    public IReadOnlyList<Killmail> Kills
    {
        get { lock (_gate) { Read(); return _kills.Values.OrderByDescending(k => k.Time).ThenByDescending(k => k.Id).ToList(); } }
    }

    public int Count { get { lock (_gate) { Read(); return _kills.Count; } } }

    /// <summary>The player's pilots the tool has asked zKillboard about: id and what was asked.</summary>
    public IReadOnlyDictionary<long, PilotAsked> Pilots
    {
        get { lock (_gate) { Read(); return new Dictionary<long, PilotAsked>(_pilots); } }
    }

    public PilotAsked? AskedOf(long pilot)
    {
        lock (_gate) { Read(); return _pilots.GetValueOrDefault(pilot); }
    }

    public void Asked(long pilot, PilotAsked asked)
    {
        lock (_gate) { Read(); _pilots[pilot] = asked; }
    }

    /// <summary>Where the live stream stopped, or null when it never ran.</summary>
    public StreamPlace? PlaceKept { get { lock (_gate) { Read(); return _place; } } }

    /// <summary>The live stream moved on. In memory: the file is written by <see cref="Save"/>.</summary>
    public void Place(long next, DateTime at)
    {
        lock (_gate) { Read(); _place = new StreamPlace(next, at); }
    }

    /// <summary>Takes them in; one already kept stays as it is. Returns how many were new.</summary>
    public int Add(IEnumerable<Killmail> kills)
    {
        var added = 0;
        lock (_gate)
        {
            Read();
            foreach (var kill in kills)
                if (_kills.TryAdd(kill.Id, kill)) added++;
        }
        return added;
    }

    /// <summary>What a number in a killmail is called, or null while CCP has not been asked or did not know.</summary>
    public string? NameOf(long id)
    {
        if (id <= 0) return null;
        lock (_gate) { Read(); return _names.GetValueOrDefault(id) is { Length: > 0 } name ? name : null; }
    }

    /// <summary>
    /// CCP was asked about these and has no name for them - a character
    /// deleted since. Kept as asked, so the next press does not ask again.
    /// </summary>
    public void Nameless(IEnumerable<long> ids)
    {
        lock (_gate)
        {
            Read();
            foreach (var id in ids) _names.TryAdd(id, "");
        }
    }

    public void Name(IEnumerable<UniverseNames.Named> names)
    {
        lock (_gate)
        {
            Read();
            foreach (var one in names) _names[one.Id] = one.Name;
        }
    }

    /// <summary>Every number the kept killmails mention that has no name yet.</summary>
    public List<long> Unnamed()
    {
        var ids = new HashSet<long>();
        lock (_gate)
        {
            Read();
            foreach (var kill in _kills.Values)
            {
                ids.Add(kill.SolarSystem);
                Of(kill.Victim);
                foreach (var attacker in kill.Attackers) Of(attacker);
            }
            ids.RemoveWhere(id => id <= 0 || _names.ContainsKey(id));
        }
        return ids.OrderBy(id => id).ToList();

        void Of(KillParty party)
        {
            ids.Add(party.Character);
            ids.Add(party.Corporation);
            ids.Add(party.Alliance);
            ids.Add(party.Ship);
            ids.Add(party.Weapon);
        }
    }

    /// <summary>
    /// Writes the file: beside itself first, then over the old one, so a
    /// power cut leaves either the old file or the new, never half of one.
    /// Killmails past <see cref="Keep"/> are dropped here, and the names only
    /// they used go with them.
    /// </summary>
    /// <returns>False when it could not be written (KIL-04); what is in memory stays.</returns>
    public bool Save(DateTime now)
    {
        File file;
        lock (_gate)
        {
            Read();
            foreach (var old in _kills.Values.Where(k => k.Time < now - Keep).Select(k => k.Id).ToList())
                _kills.Remove(old);

            var used = new HashSet<long>();
            foreach (var kill in _kills.Values)
            {
                used.Add(kill.SolarSystem);
                foreach (var party in kill.Attackers.Append(kill.Victim))
                {
                    used.Add(party.Character); used.Add(party.Corporation); used.Add(party.Alliance);
                    used.Add(party.Ship); used.Add(party.Weapon);
                }
            }
            foreach (var gone in _names.Keys.Where(id => !used.Contains(id)).ToList()) _names.Remove(gone);

            file = new File
            {
                Pilots = new(_pilots),
                Names = new(_names),
                Kills = _kills.Values.OrderByDescending(k => k.Time).ToList(),
                Next = _place?.Next ?? 0,
                NextAt = _place?.At ?? default,
            };
        }

        try
        {
            // The button and the live stream may both come here: one writes at a time.
            lock (_writing)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                var beside = _path + ".new";
                System.IO.File.WriteAllBytes(beside, JsonSerializer.SerializeToUtf8Bytes(file));
                System.IO.File.Move(beside, _path, overwrite: true);
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Problems.KillsKept.Report(_path, ex);
            return false;
        }
    }
}
