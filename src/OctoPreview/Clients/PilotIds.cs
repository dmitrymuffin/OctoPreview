using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace OctoPreview.Clients;

/// <summary>
/// A pilot's character id by name, read off the game's own log names (see
/// <see cref="ClientSettings.CharacterNames"/>) - in the background, once at
/// the start and again, at most once a minute, when somebody new turns up.
/// Starts from the ids remembered in the config, so a face is there before -
/// or without - the logs; what the logs say wins.
/// </summary>
public sealed class PilotIds
{
    private static readonly TimeSpan Again = TimeSpan.FromMinutes(1);

    private readonly Func<(string Gamelogs, string Chatlogs)> _folders;
    private readonly ConcurrentDictionary<string, long> _ids = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _lastRead = DateTime.MinValue;
    private int _reading;

    public PilotIds(Func<(string Gamelogs, string Chatlogs)> folders, IReadOnlyDictionary<string, long>? remembered = null)
    {
        _folders = folders;
        if (remembered is null) return;
        foreach (var (name, id) in remembered)
            if (name.Length > 0 && id > 0) _ids[name] = id;
    }

    /// <summary>Every name and id known now, the remembered and the logs', for the config to keep.</summary>
    public IReadOnlyDictionary<string, long> Known => new Dictionary<string, long>(_ids, StringComparer.OrdinalIgnoreCase);

    /// <summary>Fired, on a pool thread, when a read finds names it did not have.</summary>
    public event Action? Learnt;

    public long? Of(string name)
    {
        if (_ids.TryGetValue(name, out var id)) return id;
        if (DateTime.UtcNow - _lastRead > Again) Read();
        return null;
    }

    /// <summary>Reads the logs again, unless a read is already running.</summary>
    public void Read()
    {
        if (System.Threading.Interlocked.Exchange(ref _reading, 1) == 1) return;
        _lastRead = DateTime.UtcNow;

        Task.Run(() =>
        {
            try
            {
                var (gamelogs, chatlogs) = _folders();
                var added = false;
                var found = ClientSettings.CharacterNames.IdsByName(gamelogs, chatlogs);
                foreach (var (name, id) in found)
                {
                    if (name.Length == 0) continue;
                    if (!_ids.TryGetValue(name, out var had) || had != id)
                    {
                        Diagnostics.DevLog.Note("ids", had == 0 ? $"'{name}' is {id}" : $"'{name}' is {id} now, was {had}");
                        _ids[name] = id;
                        added = true;
                    }
                }
                Diagnostics.DevLog.Note("ids", $"read the logs in {gamelogs}: {found.Count} name(s), {_ids.Count} known in all");
                if (added) Learnt?.Invoke();
            }
            catch (Exception caught) { Diagnostics.ExceptionWatch.Caught(caught); }
            finally { System.Threading.Interlocked.Exchange(ref _reading, 0); }
        });
    }
}
