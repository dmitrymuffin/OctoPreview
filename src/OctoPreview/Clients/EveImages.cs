using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace OctoPreview.Clients;

/// <summary>
/// Pictures from CCP's public image server, kept on disk: pilots' portraits
/// (<see cref="Portraits"/>) and the icons of modules for the notification
/// rules.
///
/// The one place the tool goes on the network, and deliberately narrow: one
/// host (images.evetech.net), one kind of request (a picture by id), nothing
/// sent but that number - a character id CCP already knows, or the id of a
/// module type, which is public.
///
/// Downloaded once and kept on disk, with the version tag the server gave it
/// (its ETag). From then on the picture is shown from the disk at once, and once
/// a day the server is only asked whether that version is still the current one:
/// "not changed" is an answer of no bytes at all, and only a new picture is
/// downloaded again. With the switch off, or no network, the lists show what is
/// kept - or their own stand-in - and nothing is asked of anyone.
/// </summary>
public sealed class EveImages
{
    /// <summary>What a cache holds: one path on the server, one kind of file on disk.</summary>
    public sealed record Kind(string Path, string Extension)
    {
        public static readonly Kind Portrait = new("characters/{0}/portrait", "jpg");
        public static readonly Kind TypeIcon = new("types/{0}/icon", "png");
    }

    /// <summary>The size asked for. The image server serves powers of two; 64 is sharp at the 26-pixel circle on a 200% screen.</summary>
    public const int Size = 64;

    /// <summary>How often a kept picture is checked against the server. The check costs no bytes when nothing changed.</summary>
    public static readonly TimeSpan CheckEvery = TimeSpan.FromDays(1);

    private const string Host = "https://images.evetech.net";

    private readonly string _folder;
    private readonly Kind _kind;
    private readonly Func<bool> _enabled;
    private readonly HttpClient _http;
    private readonly Dispatcher _dispatcher;

    private readonly ConcurrentDictionary<long, ImageSource> _loaded = new();
    private readonly ConcurrentDictionary<long, Task> _fetching = new();
    private readonly SemaphoreSlim _lanes = new(3);

    /// <summary>
    /// How long after a failed try - no network, the server down - a picture
    /// somebody is waiting for is asked for again; doubled at every failure up
    /// to <see cref="RetryMost"/>. A tool started with Windows is often up
    /// before the network is, and its faces would otherwise stay initials until
    /// the lists happened to be built again.
    /// </summary>
    internal TimeSpan RetryAfter { get; set; } = TimeSpan.FromMinutes(1);

    private static readonly TimeSpan RetryMost = TimeSpan.FromMinutes(15);

    /// <summary>Who wants a picture that is still on its way, by id.</summary>
    private readonly Dictionary<long, List<Action<ImageSource>>> _waiting = new();

    /// <summary>How many callers are kept waiting for one picture: the rows that can show one pilot at once, with room.</summary>
    private const int MostWaiting = 8;

    /// <param name="folder">Where the pictures are kept.</param>
    /// <param name="enabled">The player's switch, read at every ask.</param>
    /// <param name="handler">For a test: answers instead of the network.</param>
    public EveImages(string folder, Kind kind, Func<bool> enabled, Dispatcher dispatcher, HttpMessageHandler? handler = null)
    {
        _folder = folder;
        _kind = kind;
        _enabled = enabled;
        _dispatcher = dispatcher;
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = TimeSpan.FromSeconds(10);

        // CCP asks every client of its services to say who it is.
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(Branding.UserAgent);
    }

    /// <summary>The file a picture is kept in.</summary>
    internal string FileOf(long id) => Path.Combine(_folder, $"{id}_{Size}.{_kind.Extension}");

    /// <summary>The server's version tag of the kept picture, beside it.</summary>
    internal string TagOf(long id) => Path.Combine(_folder, $"{id}_{Size}.etag");

    /// <summary>A kept picture was replaced by a new one from the server. Raised on the window's thread.</summary>
    public event Action? Renewed;

    /// <summary>
    /// A picture by id. Given straight away when it is already here; otherwise
    /// <paramref name="ready"/> is called on the window's thread once it arrives,
    /// and not at all if it never does - the caller's stand-in stays.
    /// </summary>
    public ImageSource? Want(long id, Action<ImageSource> ready)
    {
        if (!_enabled() || id <= 0) return null;

        if (_loaded.TryGetValue(id, out var picture)) return picture;

        var file = FileOf(id);
        if (File.Exists(file) && Load(file) is { } kept)
        {
            _loaded[id] = kept;

            // Shown now from the disk; checked quietly once a day. The file's
            // time is the time it was last confirmed, not downloaded.
            if (DateTime.UtcNow - File.GetLastWriteTimeUtc(file) >= CheckEvery) Fetch(id, null);
            return kept;
        }

        Fetch(id, ready);
        return null;
    }

    private void Fetch(long id, Action<ImageSource>? ready)
    {
        lock (_waiting)
        {
            if (ready is not null)
            {
                if (!_waiting.TryGetValue(id, out var list)) _waiting[id] = list = new();

                // Every rebuild of a list asks again while the picture is not
                // there; the rows of the builds before are gone, and with no
                // network their callbacks piled up for the whole session.
                if (list.Count >= MostWaiting) list.RemoveAt(0);
                list.Add(ready);
            }
        }

        _fetching.GetOrAdd(id, key => Task.Run(async () =>
        {
            try
            {
                // Again and again while somebody waits for it, the switch is on and
                // the failure is one that can pass. A "no such picture" is final.
                for (var wait = RetryAfter; ; wait = Min(wait + wait, RetryMost))
                {
                    if (!await Download(key).ConfigureAwait(false) || !_enabled() || !Waited(key)) break;
                    await Task.Delay(wait).ConfigureAwait(false);
                    if (!_enabled() || !Waited(key)) break;
                }
            }
            finally
            {
                // Ended without a picture - no such one, the switch off, a locked
                // file: nobody is told, and the next build of a list asks afresh.
                lock (_waiting) _waiting.Remove(key);
                _fetching.TryRemove(key, out Task? _);
            }
        }));
    }

    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;

    private bool Waited(long id)
    {
        lock (_waiting) return _waiting.ContainsKey(id);
    }

    /// <summary>Gets the picture; true when it failed for a reason that can pass and is worth another try.</summary>
    private async Task<bool> Download(long id)
    {
        await _lanes.WaitAsync().ConfigureAwait(false);
        try
        {
            var file = FileOf(id);
            var tagFile = TagOf(id);
            var kept = File.Exists(file);

            using var ask = new HttpRequestMessage(HttpMethod.Get, $"{Host}/{string.Format(System.Globalization.CultureInfo.InvariantCulture, _kind.Path, id)}?size={Size}");
            if (kept && File.Exists(tagFile) && await File.ReadAllTextAsync(tagFile).ConfigureAwait(false) is { Length: > 0 } tag)
                ask.Headers.TryAddWithoutValidation("If-None-Match", tag);

            using var answer = await _http.SendAsync(ask).ConfigureAwait(false);

            // The same picture as the one kept: nothing came, nothing to do but
            // note that it was checked.
            if (answer.StatusCode == System.Net.HttpStatusCode.NotModified && kept)
            {
                File.SetLastWriteTimeUtc(file, DateTime.UtcNow);
                return false;
            }

            if (!answer.IsSuccessStatusCode)
            {
                Diagnostics.DevLog.Note("image", $"{_kind.Path} {id}: {(int)answer.StatusCode}");
                Diagnostics.Problems.ImageServer.ReportOnce($"{_kind.Path} {id}: HTTP {(int)answer.StatusCode}");
                var status = (int)answer.StatusCode;
                return status >= 500 || status is 408 or 429;   // the server's trouble, not the picture's
            }

            var bytes = await answer.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
            if (bytes.Length == 0) return false;

            Directory.CreateDirectory(_folder);
            var temp = file + ".tmp";
            await File.WriteAllBytesAsync(temp, bytes).ConfigureAwait(false);
            File.Move(temp, file, overwrite: true);
            if (answer.Headers.ETag?.ToString() is { Length: > 0 } version)
                await File.WriteAllTextAsync(tagFile, version).ConfigureAwait(false);

            if (Load(file) is not { } picture) return false;
            _loaded[id] = picture;

            List<Action<ImageSource>>? waiting;
            lock (_waiting) { _waiting.Remove(id, out waiting); }
            _ = _dispatcher.BeginInvoke(() =>
            {
                if (waiting is not null) foreach (var ready in waiting) ready(picture);
                if (kept) Renewed?.Invoke();     // a new picture for one already shown: the lists draw it again
            });
            return false;
        }
        catch (Exception caught) when (caught is HttpRequestException or TaskCanceledException)
        {
            // No network, or a slow one: the stand-in stays, and it is asked for again.
            Diagnostics.DevLog.Note("image", $"{_kind.Path} {id}: {caught.GetType().Name}");
            Diagnostics.Problems.ImageNetwork.ReportOnce(_kind.Path.Split('/')[0], caught);
            return true;
        }
        catch (Exception caught) when (caught is IOException or UnauthorizedAccessException)
        {
            // A locked file: the stand-in stays, and the next time the list is built asks again.
            Diagnostics.DevLog.Note("image", $"{_kind.Path} {id}: {caught.GetType().Name}");
            Diagnostics.Problems.ImageDisk.ReportOnce(FileOf(id), caught);
            return false;
        }
        finally { _lanes.Release(); }
    }

    /// <summary>A kept file as a frozen picture, or null for a file that is not one.</summary>
    private static ImageSource? Load(string file)
    {
        try
        {
            var picture = new BitmapImage();
            picture.BeginInit();
            picture.CacheOption = BitmapCacheOption.OnLoad;   // the file is not held open
            picture.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            picture.DecodePixelWidth = Size;
            picture.UriSource = new Uri(file);
            picture.EndInit();
            picture.Freeze();
            return picture;
        }
        catch (Exception caught) when (caught is IOException or NotSupportedException or UnauthorizedAccessException or ArgumentException)
        {
            Diagnostics.ExceptionWatch.Caught(caught);
            return null;
        }
    }
}
