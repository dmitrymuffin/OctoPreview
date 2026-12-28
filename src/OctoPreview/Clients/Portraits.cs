using System;
using System.Net.Http;
using System.Windows.Media;
using System.Windows.Threading;

namespace OctoPreview.Clients;

/// <summary>
/// The pilots' faces, for the lists where a pilot is picked: the portraits of
/// <see cref="EveImages"/>, asked for by name. The id comes from the game's own
/// log names (<see cref="ClientSettings.CharacterNames"/>), so no lookup
/// service is asked who anyone is.
/// </summary>
public sealed class Portraits
{

    private readonly Func<string, long?> _idOf;
    private readonly EveImages _images;

    /// <param name="folder">Where the portraits are kept.</param>
    /// <param name="idOf">A pilot's character id by name, or null when the logs do not know them.</param>
    /// <param name="enabled">The player's switch, read at every ask.</param>
    /// <param name="handler">For a test: answers instead of the network.</param>
    public Portraits(string folder, Func<string, long?> idOf, Func<bool> enabled, Dispatcher dispatcher,
                     HttpMessageHandler? handler = null)
    {
        _idOf = idOf;
        _images = new EveImages(folder, EveImages.Kind.Portrait, enabled, dispatcher, handler);
        _images.Renewed += () => Renewed?.Invoke();
    }

    internal string FileOf(long id) => _images.FileOf(id);

    internal string TagOf(long id) => _images.TagOf(id);

    /// <summary>For a test: how soon a face that could not be had is asked for again.</summary>
    internal TimeSpan RetryAfter { set => _images.RetryAfter = value; }

    /// <summary>A kept portrait was replaced by a new one from the server. Raised on the window's thread.</summary>
    public event Action? Renewed;

    /// <summary>
    /// A pilot's face. Given straight away when it is already here; otherwise
    /// <paramref name="ready"/> is called once it arrives, and not at all if it
    /// never does - the caller's initials stay.
    /// </summary>
    public ImageSource? Want(string name, Action<ImageSource> ready) =>
        name.Length == 0 || _idOf(name) is not { } id ? null : _images.Want(id, ready);

    /// <summary>The same, by the character id itself - for a page that has it from the settings files rather than a name from the logs.</summary>
    public ImageSource? Want(long id, Action<ImageSource> ready) => _images.Want(id, ready);
}
