using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using OctoPreview.Input;
using OctoPreview.Interop;
using OctoPreview.Localization;

namespace OctoPreview.Preview;

/// <summary>
/// What the lamp on a line says. One dot answering two questions at once,
/// because a line has no picture to answer them with.
///
/// The rotation first, since that is what the list is: green turns with the
/// keys, grey is sitting out. An alert takes the lamp over while it lasts -
/// amber for something worth knowing, red for something worth acting on - and
/// it outranks the rotation, because a pilot who was benched and is now being
/// scrammed is exactly the pilot you want to find.
/// </summary>
public enum RowLamp
{
    /// <summary>Not logged in, or stepped over in every rotation that holds them.</summary>
    Out,

    /// <summary>In the rotation, nothing happening.</summary>
    Turning,

    /// <summary>Something worth knowing: reps, a jam, a full hold.</summary>
    Notice,

    /// <summary>Something worth acting on: losing the server, being held, a capsuleer on you.</summary>
    Alarm,
}

/// <summary>
/// One line of the compact list: who, what state they are in, and what is
/// happening to them.
///
/// Three things want to colour a line and they get three places, because a
/// single background would make all of them unreadable at once - a logistics
/// pilot in a blue row flashing red is a purple row that says neither.
///
///   * <see cref="Role"/>  - a band down the left edge. Who this is. Never covered.
///   * <see cref="Alert"/> - the whole line. What is happening. Takes the row.
///   * <see cref="Active"/> - a hairline around it. Where the player is.
///
/// <see cref="Stack"/> is the tile's stack laid on its side: the colour of
/// every live notification with a word, highest first, drawn as a bar each at
/// the right end of the line beside <see cref="Word"/>, the top one's word.
/// </summary>
public readonly record struct CompactRow(
    string Key,
    string Name,
    IntPtr Handle,
    bool InGame,
    bool Active,
    RowLamp Lamp,
    Color Role,
    Color? Alert,
    string Word,
    Alerts.IncomingRates Readings,
    bool Locked = false,
    string System = "",
    Controls.MeterReading? Meter = null,
    IReadOnlyList<Color>? Stack = null,
    bool SittingOut = false,
    Color? Frame = null,
    RowTrouble Trouble = RowTrouble.None,
    string Note = "");

/// <summary>
/// What is wrong with a line's window, the way a tile says it: a word after the
/// name, and for a client that lost the server the red the tile's ring wears.
/// </summary>
public enum RowTrouble
{
    None,

    /// <summary>Not answering, or on another desktop: the window, not the pilot.</summary>
    Window,

    /// <summary>The server is gone - the one state nothing else on screen shows.</summary>
    Dropped,
}

/// <summary>
/// How a pilot out of the rotation is marked (see <see cref="Config.PreviewSettings.SkipFade"/>):
/// how solid what is theirs stays, a cross or none, the name struck through or not.
/// </summary>
public readonly record struct SkipLook(double Share, bool Cross, bool Strike)
{
    public static readonly SkipLook None = new(1, false, false);
}

/// <summary>
/// One group inside a list: its name, and its pilots in rotation order.
///
/// A list holds one of these when a group is shown on its own, and several
/// when groups are put together into one window. They keep their own headers
/// rather than running into one another, because the keys are per group: a
/// line under "Belts" turns with the Belts rotation, and a flat column of
/// twenty pilots could not say that.
///
/// <see cref="Id"/> is the group's, for what the hand does to it - a new order
/// of its lines, folding it away. <see cref="Folded"/> shows the header alone.
/// </summary>
public readonly record struct CompactSection(string Name, IReadOnlyList<CompactRow> Rows, string Id = "", bool Folded = false);

/// <summary>
/// A whole group as a column of lines instead of a wall of mirrors.
///
/// Twelve mirrors at 160x87 are half a screen; twelve lines are a strip you can
/// afford to keep open all evening. On the machines the testers run - eight to
/// twelve clients on hardware chosen for being cheap - the difference is not
/// only space: a mirror costs the compositor work every frame and a line costs
/// nothing.
///
/// Three things it gets for free, and they matter as much as the space. The
/// rotation order becomes visible, because the first line is the first client
/// the keys will step to. The geometry arguments disappear, because this is one
/// window rather than a dozen that have to be told how to touch each other. And
/// a pilot who is not logged in is a grey line rather than a hole where a
/// preview used to be.
///
/// **The list never changes its own size.** The game may change what a line
/// says - its colour, its word, its numbers - and may never change how much
/// room the list takes. A battleship landing on a pack of twenty and switching
/// on a smartbomb is twenty alerts in one second; a list that opened a mirror
/// for each of them would fill the screen at the exact moment the player needs
/// it, and would ask DWM for twenty registrations at once besides. Geometry
/// moves for the hand only: hovering, clicking, dragging.
/// </summary>
public sealed class CompactList : Window
{
    /// <summary>
    /// Taller than a caption strip, shorter than a button.
    ///
    /// Taken from the game's own watch list, which is the same widget for the
    /// same eye: a column of pilots read sideways a hundred times an evening.
    /// Its shapes are worth borrowing - a bar across the whole line, a count in
    /// the header, this much room around the text. Its skin is not: a window
    /// that looks like the client is a window nobody can tell from the client,
    /// in a screenshot or in a fight.
    /// </summary>
    private const double RowHeight = 22;

    private const double FrameThickness = 2;

    /// <summary>
    /// How solid an alert makes its line. The game fills the whole row and so
    /// does this: at a fifth of an alpha it read as a highlight, and a signal
    /// meant for the corner of the eye cannot be a highlight.
    /// </summary>
    internal const double AlertFill = 150;

    /// <summary>
    /// Fixed, and that is the point rather than a shortcut.
    ///
    /// Sized to its content, the list was 145 pixels wide while nothing was
    /// happening and 240 the moment a word and a set of numbers arrived - so a
    /// fight made it jump sideways under the cursor and over whatever it was
    /// beside. Width belongs to the player: names are trimmed to fit it, the
    /// numbers keep the right edge, and the game cannot move it.
    /// </summary>
    ///
    /// 520, because that is the width at which every column of a line has its
    /// room - the system, the numbers, the meter and the stack - and a name of
    /// twenty letters still fits. The wheel narrows it from there.
    private const double DefaultWidth = 520;

    // The window's own tokens, not a second palette: what is green, grey, amber
    // and red here is green, grey, amber and red on the page that sets it up.
    private static Color Of(Brush token) => ((SolidColorBrush)token).Color;

    private static readonly Color Ink     = Of(Controls.Ui.Ink);
    private static readonly Color Faint   = Of(Controls.Ui.Sub);
    private static readonly Color Dim     = Of(Controls.Ui.Faint);
    private static readonly Color Live    = Of(Controls.Ui.Live);
    private static readonly Color Asleep  = Of(Controls.Ui.Sleeping);
    private static readonly Color Ailing  = Of(Controls.Ui.Ailing);
    private static readonly Color Danger  = Of(Controls.Ui.Danger);
    private static readonly Color Edge    = Of(Controls.Ui.BlockEdge);

    /// <summary>The tool's own amber: the outline of whoever is in front when no colour was set for it.</summary>
    private static Color Accent => Controls.Ui.AccentColour;

    /// <summary>Darker than the window's pane: this one lies over the game, not over the tool.</summary>
    private static readonly Color Fill    = Color.FromRgb(16, 18, 22);

    /// <summary>The line under the pointer: the same faint lift a row of the tool's pages gets.</summary>
    private static readonly Color Lift    = Color.FromArgb(20, 255, 255, 255);

    /// <summary>The corner of a rounded list: a preview's own.</summary>
    private const double Corner = ThumbnailWindow.CornerRadiusRound;

    /// <summary>The dark chip the numbers sit on while their line is lit.</summary>
    private static readonly Color ChipFill = Color.FromArgb(200, 16, 18, 22);

    private readonly StackPanel _rows = new();
    private readonly Border _frame;

    /// <summary>Whether the meter is drawn at all - the readings' model is not plain numbers. Set by the host.</summary>
    public bool MeterWanted { get; set; }

    /// <summary>Whether the system is shown in lists. Set by the host.</summary>
    public bool SystemWanted { get; set; }

    /// <summary>How the lines of pilots out of the rotation look. Set by the host.</summary>
    public SkipLook Skipped { get; set; } = SkipLook.None;

    /// <summary>The columns every line is laid out by, for this width and these two switches.</summary>
    private CompactColumns _plan;

    /// <summary>Works the plan out again when the width or a switch has changed, and lays every line out by it.</summary>
    private void Replan()
    {
        var plan = CompactColumns.For(Width, MeterWanted, SystemWanted);
        if (plan == _plan) return;

        _plan = plan;
        foreach (var line in _lines.Values) Lay(line);
    }

    private void Lay(Line line)
    {
        Slot(line.StackSlot, _plan.Stack);
        Slot(line.MeterSlot, _plan.Meter);
        Slot(line.ReadingsSlot, _plan.Readings);
        Slot(line.SystemSlot, _plan.System);
    }

    private static void Slot(FrameworkElement slot, double width)
    {
        slot.Width = width;
        slot.Visibility = width > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// Lines by section and pilot. The pair, not the pilot alone: one pilot can
    /// be in two groups that are shown together, and each of those lines belongs
    /// to a different rotation.
    /// </summary>
    private readonly Dictionary<string, Line> _lines = new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, Header> _headers = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A group's header: its name and count, and on a folded group the loudest thing under it.</summary>
    private sealed class Header
    {
        public required Border Root { get; init; }
        public required TextBlock Name { get; init; }
        public required TextBlock Count { get; init; }

        /// <summary>The loudest line of a folded group: its word and its pilot.</summary>
        public required TextBlock Loud { get; init; }

        /// <summary>The chevron's turn: along the header when folded, down when open.</summary>
        public required RotateTransform Turn { get; init; }
        public bool? Folded { get; set; }
        public string Id { get; set; } = "";

        /// <summary>The alert a folded group shows through its header, if any.</summary>
        public Color? Alert { get; set; }
        public bool Hot { get; set; }

        /// <summary>The windows folded away under it, each with its outline's colour; empty while the group is open.</summary>
        public IReadOnlyList<(IntPtr Handle, Color? Frame)> Under { get; set; } = Array.Empty<(IntPtr, Color?)>();
    }

    /// <summary>
    /// What a section's lines and header are filed under: the group, not its
    /// name. Two groups of one name in the shared window used to fight over
    /// one set of lines.
    /// </summary>
    private static string KeyOf(CompactSection section) => section.Id.Length > 0 ? section.Id : section.Name;

    private static string LineKey(CompactSection section, string pilot) => KeyOf(section) + "\u0000" + pilot;

    private IntPtr _self = IntPtr.Zero;
    private Point _dragOrigin;
    private bool _dragging;

    /// <summary>A gesture took this press, so the button coming up is not a click.</summary>
    private bool _gestured;

    /// <summary>A line was clicked: switch to that client.</summary>
    public event Action<CompactRow>? Picked;

    /// <summary>How late the last pick was handled, in milliseconds after the button came up.</summary>
    public int PickLagMs { get; private set; }

    /// <summary>A group's lines were dragged into a new order: the group's id, and its shown pilots in that order.</summary>
    public event Action<string, IReadOnlyList<string>>? Reordered;

    /// <summary>A group's header was clicked: fold its lines away, or bring them back.</summary>
    public event Action<string>? FoldToggled;

    /// <summary>The line the left button went down on, until it comes up: a click, or the start of a drag.</summary>
    private Line? _pressed;
    private Point _pressedAt;

    /// <summary>A line is being dragged to a new place in its group.</summary>
    private bool _reordering;

    /// <summary>How far the pointer travels before a press on a line is a drag rather than a click.</summary>
    private const double ReorderSlop = 6;

    /// <summary>The configured gesture: take this pilot out of the rotation, or put them back.</summary>
    public event Action<CompactRow>? SkipToggled;

    /// <summary>The configured gesture: put this pilot in the hot group.</summary>
    public event Action<CompactRow>? HotRequested;

    /// <summary>
    /// The two gestures the player set for previews, so a line answers to the
    /// same hand as a tile. A group being shown as a list is the same group; a
    /// gesture that worked on it yesterday, when it was tiles, has to work on it
    /// today - anything else makes the view mode a second thing to remember.
    /// </summary>
    public Gesture SkipGesture { get; set; } = Gesture.None;

    public Gesture HotGesture { get; set; } = Gesture.None;

    /// <summary>
    /// The pointer came to rest on a line - with where that line is, so whatever
    /// opens beside it needs no lookup. Null when the pointer has left them all.
    ///
    /// The rectangle comes from the line itself because one pilot can have two
    /// lines in a window, in two groups shown together, and asking by name would
    /// answer with whichever came first.
    /// </summary>
    public event Action<CompactRow?, Rect>? Hovered;

    /// <summary>The list was dragged to a new place, or the wheel changed its width.</summary>
    public event Action? Moved;

    /// <summary>
    /// The other overlays on screen, for the magnetic drag - in device pixels,
    /// like everything else on the drag path.
    ///
    /// A list is an overlay among overlays: it should come to rest against a
    /// preview, and two lists put side by side should meet, the same way two
    /// previews do. Lining them up by eye is what the magnet exists to spare
    /// everybody.
    /// </summary>
    public Func<CompactList, IReadOnlyList<Rect>>? SnapNeighbours { get; set; }

    /// <summary>This window's rectangle in device pixels.</summary>
    public bool TryGetDeviceRect(out Rect rect)
    {
        rect = default;
        if (_self == IntPtr.Zero) return false;
        if (!NativeMethods.GetWindowRect(_self, out var r)) return false;
        if (r.Width <= 0 || r.Height <= 0) return false;

        rect = new Rect(r.Left, r.Top, r.Width, r.Height);
        return true;
    }

    /// <summary>
    /// How far this overlaps a neighbour when they butt up: one border, so the
    /// two borders land on each other. The same rule and the same arithmetic as
    /// a preview, because this window has the same border.
    /// </summary>
    private double BorderBleedDevice()
    {
        var scale = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice.M11 ?? 1;
        return FrameThickness * scale;
    }

    /// <summary>Where the pointer says this is, before the magnet has its say.</summary>
    private Point _unsnappedDevice;

    /// <summary>The narrowest and widest the wheel may make it.</summary>
    private const double Narrowest = 150, Widest = 640;

    /// <summary>
    /// One notch of the wheel, in pixels. A step you can feel without having to
    /// hunt: eight notches take the list across its whole range.
    /// </summary>
    private const double WidthStep = 20;

    public CompactList()
    {
        WindowStyle         = WindowStyle.None;
        ResizeMode          = ResizeMode.NoResize;
        ShowInTaskbar       = false;
        Topmost             = true;
        ShowActivated       = false;
        SnapsToDevicePixels = true;
        SizeToContent       = SizeToContent.Height;
        Width               = DefaultWidth;

        // Layered from birth, like a crop and unlike a preview, because the lock
        // has to be able to make this window let clicks through - and WPF grants
        // WS_EX_LAYERED no other way than this flag, decided before the handle
        // exists. The background stays opaque; nothing here is see-through.
        // The fill is the frame's, so the frame can have corners: outside them
        // the window is nothing at all, to the eye and to the mouse.
        AllowsTransparency  = true;
        Background          = System.Windows.Media.Brushes.Transparent;

        _frame = new Border
        {
            BorderThickness = new Thickness(FrameThickness),
            BorderBrush = Frozen(Edge),
            Background = Frozen(Fill),
            Child = _rows,
        };
        _rows.SizeChanged += (_, _) => ApplyCorners();
        ApplyCorners();

        Content = _frame;

        MouseLeave += (_, _) => Hovered?.Invoke(null, Rect.Empty);
    }

    private bool _round = true;

    /// <summary>
    /// Rounded like the previews, by the same switch ("Rounded corners"): a
    /// square list beside rounded tiles was a window from another tool.
    /// </summary>
    public bool RoundCorners
    {
        get => _round;
        set
        {
            if (_round == value) return;
            _round = value;
            ApplyCorners();
        }
    }

    /// <summary>The frame's corners, and the lines cut to fit inside them - a lit last line must not poke out of a round corner.</summary>
    private void ApplyCorners()
    {
        var radius = _round ? Corner : 0;
        if (_frame.CornerRadius.TopLeft != radius) _frame.CornerRadius = new CornerRadius(radius);

        var inner = radius - FrameThickness;
        if (inner <= 0 || _rows.ActualWidth <= 0 || _rows.ActualHeight <= 0) { _rows.Clip = null; return; }

        var clip = new RectangleGeometry(new Rect(0, 0, _rows.ActualWidth, _rows.ActualHeight), inner, inner);
        clip.Freeze();
        _rows.Clip = clip;
    }

    /// <summary>
    /// Whether clicks pass straight through to whatever is behind - the locked
    /// state, the same one Alt+F12 puts the previews and crops into. A list that
    /// stayed draggable while everything else was nailed down would be the one
    /// overlay the lock does not reach.
    /// </summary>
    public bool ClickThrough { get; private set; }

    public void SetClickThrough(bool value)
    {
        if (ClickThrough == value) return;

        ClickThrough = value;
        ApplyExtendedStyles();

        // Nothing is being hovered through a locked window, and a mirror left
        // open beside it would sit there until something else moved.
        if (value) Hovered?.Invoke(null, Rect.Empty);
    }

    /// <summary>
    /// A header above each group's lines, with how many are in it - straight
    /// from the watch list, where the number saves counting the lines.
    /// </summary>
    private Header HeaderFor(string key)
    {
        if (_headers.TryGetValue(key, out var existing)) return existing;

        // The chevron of the groups tree, standing where a line has its lamp, so
        // a group's name starts on the line its pilots' names start on.
        var turn = new RotateTransform(90);
        var chevron = Controls.Ui.Glyph("\uE76C", 8, Controls.Ui.Sub);
        chevron.Margin = new Thickness(11, 0, 7, 0);
        chevron.RenderTransformOrigin = new Point(0.5, 0.5);
        chevron.RenderTransform = turn;

        var name = new TextBlock
        {
            Foreground = Frozen(Faint),
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var count = new TextBlock
        {
            Foreground = Frozen(Dim),
            FontSize = 11,
            Margin = new Thickness(6, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var loud = new TextBlock
        {
            Foreground = Frozen(Colors.White),
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(10, 0, 7, 0),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };

        var content = new DockPanel { LastChildFill = true };
        foreach (var part in new UIElement[] { chevron, name, count })
        {
            DockPanel.SetDock(part, Dock.Left);
            content.Children.Add(part);
        }
        content.Children.Add(loud);

        var header = new Header
        {
            Root = new Border
            {
                Child = content, Cursor = Cursors.Hand, Background = Frozen(Colors.Transparent),
                MinHeight = RowHeight,
                BorderThickness = new Thickness(1), BorderBrush = Frozen(Colors.Transparent),
            },
            Name = name, Count = count, Loud = loud, Turn = turn,
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(header.Root, "list.header");

        header.Root.MouseEnter += (_, _) => { header.Hot = true; Ground(header); };
        header.Root.MouseLeave += (_, _) => { header.Hot = false; Ground(header); };

        // A click on the header folds the group into it, or opens it again -
        // the hand changing the list's size, which is the only hand allowed to.
        header.Root.MouseLeftButtonUp += (_, e) =>
        {
            if (_reordering || header.Id.Length == 0) return;
            e.Handled = true;
            FoldToggled?.Invoke(header.Id);
        };

        _headers[key] = header;
        return header;
    }

    /// <summary>
    /// What a folded header says besides its name: the loudest line under it -
    /// an alarm before a notice, the first in rotation order among equals - so
    /// folding a group away never hides a scram. The header takes the line's
    /// colour and its word; its size does not change for it.
    /// </summary>
    ///
    /// Chosen by the lamp, not by the colour: the colour is the blink and goes
    /// out between beats, and a header that lost its word on every off-beat
    /// said "SCRAM" half the time.
    private static CompactRow? Loudest(IReadOnlyList<CompactRow> rows) =>
        rows.Where(r => r.Lamp is RowLamp.Alarm or RowLamp.Notice)
            .OrderBy(r => r.Lamp == RowLamp.Alarm ? 0 : 1)
            .Cast<CompactRow?>()
            .FirstOrDefault();

    /// <summary>How long the chevron takes to turn - the groups tree's own fold.</summary>
    private static readonly Duration TurnTime = new(TimeSpan.FromMilliseconds(180));

    private void WriteHeader(Header header, CompactSection section)
    {
        header.Id = section.Id;
        header.Under = section.Folded
            ? section.Rows.Select(r => (r.Handle, r.Frame)).ToList()
            : Array.Empty<(IntPtr, Color?)>();

        var front = section.Folded ? section.Rows.Where(r => r.Active).Cast<CompactRow?>().FirstOrDefault() : null;
        Outline(header.Root, front is not null, front?.Frame);

        // The chevron turns under the hand that folded the group; a list that
        // opens already folded simply has it lying.
        if (header.Folded != section.Folded)
        {
            var angle = section.Folded ? 0 : 90;
            if (header.Folded is not null && Controls.Shell.Motion)
                header.Turn.BeginAnimation(RotateTransform.AngleProperty,
                    new DoubleAnimation(angle, TurnTime) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            else
            {
                header.Turn.BeginAnimation(RotateTransform.AngleProperty, null);
                header.Turn.Angle = angle;
            }
            header.Folded = section.Folded;
        }

        var count = section.Rows.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var loud = section.Folded ? Loudest(section.Rows) : null;
        var said = loud is { } row ? row.Word.Length > 0 ? $"{row.Word} \u2014 {row.Name}" : row.Name : "";

        if (header.Name.Text != section.Name) header.Name.Text = section.Name;
        if (header.Count.Text != count) header.Count.Text = count;
        if (header.Loud.Text != said) header.Loud.Text = said;

        // On a lit header everything is white: grey letters on a red bar are a rumour of letters.
        header.Name.Foreground = Frozen(loud is null ? Faint : Colors.White);
        header.Count.Foreground = Frozen(loud is null ? Dim : Colors.White);

        var name = $"{section.Name} [{count}]" + (said.Length > 0 ? $" \u00B7 {said}" : "");
        if (System.Windows.Automation.AutomationProperties.GetName(header.Root) != name)
            System.Windows.Automation.AutomationProperties.SetName(header.Root, name);

        header.Alert = loud?.Alert;
        Ground(header);
    }

    /// <summary>What lies under a header's words: its folded group's alert, the pointer's lift, or nothing.</summary>
    private void Ground(Header header) =>
        header.Root.Background = Frozen(header.Alert is { } colour ? Lit(colour) : header.Hot && !_reordering ? Lift : Colors.Transparent);

    /// <summary>
    /// The alert bar's colour. The alpha it arrives with is the blink - the same
    /// beat as the ring on a preview - scaled into the bar's own strength.
    /// </summary>
    private static Color Lit(Color colour) => Color.FromArgb((byte)(colour.A * AlertFill / 255), colour.R, colour.G, colour.B);

    /// <summary>
    /// Brings the list in line with what is happening. Lines are made once and
    /// then only written to: rebuilding them every tick would throw away the
    /// hover the player is in the middle of, and make the list flicker under
    /// their cursor.
    /// </summary>
    public void Show(IReadOnlyList<CompactSection> sections)
    {
        var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var section in sections)
        foreach (var row in section.Rows)
            wanted.Add(LineKey(section, row.Key));

        foreach (var gone in _lines.Keys.Where(k => !wanted.Contains(k)).ToList())
        {
            if (_pressed == _lines[gone]) CancelReorder();
            _rows.Children.Remove(_lines[gone].Root);
            _lines.Remove(gone);
        }

        foreach (var gone in _headers.Keys.Where(n => sections.All(s => !KeyOf(s).Equals(n, StringComparison.OrdinalIgnoreCase))).ToList())
        {
            _rows.Children.Remove(_headers[gone].Root);
            _headers.Remove(gone);
        }

        // Rebuilt in order, element by element, and only moved when it is not
        // already where it belongs - a line that is written to rather than made
        // again keeps the hover the player is in the middle of.
        Replan();

        var at = 0;

        foreach (var section in sections)
        {
            var header = HeaderFor(KeyOf(section));
            WriteHeader(header, section);

            // While a line is being dragged its group's order is the hand's, not
            // the data's: everything is still written to, nothing is moved.
            if (!_reordering) Place(header.Root, at);
            at++;

            foreach (var row in section.Rows)
            {
                var key = LineKey(section, row.Key);

                if (!_lines.TryGetValue(key, out var line))
                {
                    line = Build(row);
                    Lay(line);
                    _lines[key] = line;
                }

                line.Section = section.Id;
                line.SectionName = section.Name;

                // Folded is the header alone; the lines are kept, only not shown,
                // so opening it again is the same lines and not new ones.
                var shown = section.Folded ? Visibility.Collapsed : Visibility.Visible;
                if (line.Root.Visibility != shown) line.Root.Visibility = shown;

                if (!_reordering) Place(line.Root, at);
                at++;
                Write(line, row);
            }
        }
    }

    /// <summary>
    /// Moves the outline to the line of the client in front, and nothing else.
    ///
    /// Apart from <see cref="Show"/> because it is asked for at every step of a
    /// roll, at the moment of the step. The list used to learn who is in front
    /// with the rest, once a second, and a tester turning ten clients every
    /// 0.2 s (16.12) saw one step in five marked and the others passed over. A
    /// group folded into its header wears the outline on the header.
    /// </summary>
    public void MarkActive(IntPtr handle)
    {
        foreach (var line in _lines.Values)
        {
            var active = handle != IntPtr.Zero && line.Row.Handle == handle;
            if (line.Row.Active == active) continue;

            line.Row = line.Row with { Active = active };
            WriteActive(line);
        }

        foreach (var header in _headers.Values)
        {
            var under = handle == IntPtr.Zero ? default : header.Under.FirstOrDefault(u => u.Handle == handle);
            Outline(header.Root, under.Handle != IntPtr.Zero, under.Frame);
        }
    }

    private static void WriteActive(Line line)
    {
        line.Name.FontWeight = line.Row.Active ? FontWeights.SemiBold : FontWeights.Normal;
        Outline(line.Root, line.Row.Active, line.Row.Frame);
    }

    /// <summary>
    /// Whoever is in front is outlined in the colour their preview's active
    /// frame has - their own, their account's, their group's or everybody's -
    /// so "the active frame is green" is true of a tile and of a line alike;
    /// the tool's amber when no colour came with the line. An outline rather
    /// than a wash, so it cannot be read as an alert, and rather than the left
    /// edge, which belongs to the role.
    /// </summary>
    private static void Outline(Border element, bool on, Color? colour = null) =>
        element.BorderBrush = Frozen(on ? colour ?? Accent : Colors.Transparent);

    /// <summary>
    /// Puts the list back above everything if it is not there, and says so; null
    /// when nothing was wrong. The previews have had this since November
    /// (<see cref="ThumbnailWindow.KeepStanding"/>); a list loses its place the same way.
    /// </summary>
    public string? KeepStanding()
    {
        if (_self == IntPtr.Zero || !IsVisible) return null;

        var below = (NativeMethods.GetWindowLongW(_self, NativeMethods.GWL_EXSTYLE) & NativeMethods.WS_EX_TOPMOST) == 0;
        if (!below && NativeMethods.IsWindowVisible(_self)) return null;

        NativeMethods.SetWindowPos(_self, NativeMethods.HWND_TOPMOST, 0, 0, 0, 0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
        return below ? "had lost its place above everything" : "was not on screen though shown";
    }

    private void Place(UIElement element, int index)
    {
        var where = _rows.Children.IndexOf(element);
        if (where == index) return;

        if (where >= 0) _rows.Children.Remove(element);
        _rows.Children.Insert(Math.Min(index, _rows.Children.Count), element);
    }

    /// <summary>
    /// Where an element of this list is on the screen, in the units a window's
    /// Left and Top use, so whatever opens beside it can be put there.
    /// </summary>
    private Rect RectOf(FrameworkElement element)
    {
        if (element.ActualHeight <= 0) return Rect.Empty;
        if (PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice is not { } fromDevice) return Rect.Empty;

        try
        {
            var topLeft = element.PointToScreen(new Point(0, 0));
            var bottomRight = element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight));
            return new Rect(fromDevice.Transform(topLeft), fromDevice.Transform(bottomRight));
        }
        catch (Exception caught)
        {
            Diagnostics.ExceptionWatch.Caught(caught);
            return Rect.Empty;
        }
    }

    private sealed class Line
    {
        public required Border Root { get; init; }
        public required Border Band { get; init; }
        public required Ellipse Lamp { get; init; }

        /// <summary>The cross of a pilot out of the rotation, in the lamp's place.</summary>
        public required Path Cross { get; init; }

        /// <summary>Everything on the line, for the fade; the line's own colour is behind it.</summary>
        public required FrameworkElement Content { get; init; }
        public required TextBlock Name { get; init; }
        public required TextBlock Word { get; init; }
        public required Border Plate { get; init; }
        public required StackPanel Bars { get; init; }
        public required TextBlock Readings { get; init; }
        public required Border ReadingsChip { get; init; }

        /// <summary>The four columns the plan sizes.</summary>
        public required FrameworkElement StackSlot { get; init; }
        public required FrameworkElement MeterSlot { get; init; }
        public required FrameworkElement ReadingsSlot { get; init; }
        public required FrameworkElement SystemSlot { get; init; }

        /// <summary>What the stack last showed, so a frame that changes nothing draws nothing.</summary>
        public IReadOnlyList<Color> Marks { get; set; } = Array.Empty<Color>();

        /// <summary>What the readings last said, so a frame that changes nothing writes nothing.</summary>
        public Alerts.IncomingRates Said { get; set; }
        public required Controls.MiniMeter Meter { get; init; }
        public required Border Skip { get; init; }
        public required TextBlock SkipWord { get; init; }
        public required TextBlock System { get; init; }
        public CompactRow Row { get; set; }

        /// <summary>The pointer is on this line.</summary>
        public bool Hot { get; set; }

        /// <summary>What the name last said, word after it included, so a frame that changes nothing writes nothing.</summary>
        public (string Name, string Note, RowTrouble Trouble) Named { get; set; }

        /// <summary>The group this line is in, and its name - the key its line is filed under.</summary>
        public string Section { get; set; } = "";
        public string SectionName { get; set; } = "";
    }

    private static readonly Geometry CrossShape = Geometry.Parse("M1,1 L9,9 M9,1 L1,9");

    private Line Build(CompactRow row)
    {
        var lamp = new Ellipse
        {
            Width = 8, Height = 8,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(7, 0, 7, 0),
        };

        // Out of the rotation: the preview's cross, the size of a lamp and in
        // the lamp's place, so nothing on the line moves for it.
        var cross = new Path
        {
            Data = CrossShape,
            Stroke = Frozen(Ink),
            StrokeThickness = 2,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Width = 10, Height = 10,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed,
        };
        var lampSlot = new Grid();
        lampSlot.Children.Add(lamp);
        lampSlot.Children.Add(cross);

        var name = new TextBlock
        {
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MinWidth = 96,
        };

        // The stack, on its side, at the right end of the line: a bar in each
        // live notification's colour, then the top one's word, on a plate of
        // that colour that fades out to the left. The same place on every line,
        // so the eye finds it down a column of twenty without reading any.
        var word = new TextBlock
        {
            FontSize = 11,
            FontWeight = FontWeights.Bold,
            Foreground = Frozen(Colors.White),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };

        var bars = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        var plateContent = new StackPanel { Orientation = Orientation.Horizontal };
        plateContent.Children.Add(bars);
        plateContent.Children.Add(word);

        var plate = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            Padding = new Thickness(16, 0, 6, 0),
            Child = plateContent,
            Visibility = Visibility.Collapsed,
        };
        var stackSlot = new Grid { ClipToBounds = true };
        stackSlot.Children.Add(plate);

        // The numbers keep their column: squeezed when three of them are more
        // than it holds, never pushing anything else along.
        var readings = new TextBlock
        {
            FontSize = 11,
            Foreground = Frozen(Faint),
            VerticalAlignment = VerticalAlignment.Center,
        };
        // On a lit line the numbers sit on a dark chip of their own: red digits
        // on a red row are a rumour of digits.
        var readingsChip = new Border { CornerRadius = new CornerRadius(3), Padding = new Thickness(3, 0, 3, 0), Child = readings };
        var readingsSlot = new Viewbox
        {
            Child = readingsChip,
            Stretch = Stretch.Uniform,
            StretchDirection = StretchDirection.DownOnly,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(6, 0, 0, 0),
        };

        // The same readings as a shape, when the meter's model asks for one. Its
        // column is kept on a quiet pilot too, so nothing beside it moves when a
        // fight starts.
        var meter = new Controls.MiniMeter
        {
            Width = CompactColumns.MeterWidth - 8,
            Height = 10,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            Visibility = Visibility.Collapsed,
        };
        var meterSlot = new Grid();
        meterSlot.Children.Add(meter);

        // The word a line wears when its client outranks the tool: SKIP, the
        // same word the tile shows across its picture, so "a hotkey will pass
        // this one by" reads the same in both places. It was a red padlock
        // until 20.11 - too small, and red said "danger" about a window that is
        // merely stepped over. Collapsed until it is wanted, so it takes no
        // room on the lines that switch fine.
        var skipWord = new TextBlock
        {
            FontSize = 9,
            FontWeight = FontWeights.Bold,
            Foreground = Frozen(Ink),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var skip = new Border
        {
            Child = skipWord,
            Background = Frozen(Asleep),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(5, 1, 5, 1),
            Margin = new Thickness(6, 0, 2, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed,
        };

        // The solar system the pilot is in, in its own column after the name,
        // written the way the tile writes it - a white bar, then the name - and
        // dim, so it reads as "where", not "what is happening". It fades in when
        // it changes - see Write - and does not move.
        var system = new TextBlock
        {
            FontSize = 11,
            Foreground = Frozen(Faint),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var systemSlot = new DockPanel { Margin = new Thickness(6, 0, 0, 0), Visibility = Visibility.Collapsed };
        var systemBar = new Rectangle
        {
            Width = 2, Height = 11,
            Fill = Frozen(Faint),
            Margin = new Thickness(0, 0, 4, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        DockPanel.SetDock(systemBar, Dock.Left);
        systemSlot.Children.Add(systemBar);
        systemSlot.Children.Add(system);

        // Docked right in this order: the stack takes the end of the line, then
        // the meter, the numbers and the system, each in a column of the plan's
        // width, and the name has whatever is left - so nothing that happens on
        // a line moves anything on it.
        // The role band. Wide enough to read out of the corner of an eye, and
        // drawn over whatever the alert does to the row, so "which of these
        // twenty is the logi" survives the moment it matters.
        var band = new Border { Width = 4 };

        var content = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(band, Dock.Left);
        DockPanel.SetDock(lampSlot, Dock.Left);
        DockPanel.SetDock(stackSlot, Dock.Right);
        DockPanel.SetDock(meterSlot, Dock.Right);
        DockPanel.SetDock(readingsSlot, Dock.Right);
        DockPanel.SetDock(systemSlot, Dock.Right);
        DockPanel.SetDock(skip, Dock.Right);
        content.Children.Add(band);
        content.Children.Add(lampSlot);
        content.Children.Add(stackSlot);
        content.Children.Add(meterSlot);
        content.Children.Add(readingsSlot);
        content.Children.Add(systemSlot);
        content.Children.Add(skip);
        content.Children.Add(name);

        var root = new Border
        {
            Height = RowHeight,
            Child = content,
            Cursor = Cursors.Hand,
            Background = Frozen(Colors.Transparent),

            // Always one pixel, transparent when there is nothing to say: a
            // border that appears would move the text inside it by a pixel
            // every time the player switched clients.
            BorderThickness = new Thickness(1),
            BorderBrush = Frozen(Colors.Transparent),
        };

        var line = new Line
        {
            Root = root, Band = band, Lamp = lamp, Cross = cross, Content = content, Name = name,
            Word = word, Plate = plate, Bars = bars, Readings = readings, ReadingsChip = readingsChip, Meter = meter, Skip = skip, SkipWord = skipWord, System = system,
            StackSlot = stackSlot, MeterSlot = meterSlot, ReadingsSlot = readingsSlot, SystemSlot = systemSlot,
            Row = row,
        };

        // Down rather than up, and before anything else, exactly as a preview
        // does it: a gesture bound to the left button must not also count as a
        // click that switches clients.
        root.PreviewMouseDown += (_, e) =>
        {
            var raise = SkipGesture.Matches(e.ChangedButton, Keyboard.Modifiers) ? SkipToggled
                      : HotGesture.Matches(e.ChangedButton, Keyboard.Modifiers)  ? HotRequested
                      : null;

            if (raise is null) return;

            // Only the left button's release comes back through here to be
            // skipped. Set for the middle or a side button it stayed set, and
            // ate the next left click on the list.
            _gestured = e.ChangedButton == MouseButton.Left;
            e.Handled = true;
            raise.Invoke(line.Row);
        };

        // Down notes the press: whether it is a click or the start of a drag
        // to a new place in the group is for the pointer to say.
        root.MouseLeftButtonDown += (_, e) =>
        {
            _pressed = line;
            _pressedAt = e.GetPosition(this);
        };

        root.MouseLeftButtonUp += (_, e) =>
        {
            _pressed = null;
            if (_gestured) { _gestured = false; return; }
            if (_dragging || _reordering) return;

            PickLagMs = Diagnostics.InputLag.Since(e.Timestamp);
            Picked?.Invoke(line.Row);
        };
        root.MouseEnter += (_, _) =>
        {
            line.Hot = true;
            Ground(line);
            Hovered?.Invoke(line.Row, RectOf(line.Root));
        };
        root.MouseLeave += (_, _) => { line.Hot = false; Ground(line); };

        return line;
    }

    private void Write(Line line, CompactRow row)
    {
        line.Row = row;

        // A line the keys pass by is dimmed like the tile under SKIP: grey lamp,
        // faint name. An alert still lights the lamp - that is the pilot to find.
        //
        // A client that lost the server has the red of its tile's ring, whatever
        // else is true of it: it turns with the keys like any other, and the
        // lamp is the one place a line can say so.
        line.Lamp.Fill = Frozen(row.Lamp switch
        {
            RowLamp.Alarm   => Danger,
            RowLamp.Notice  => Ailing,
            _ when row.Trouble == RowTrouble.Dropped => Danger,
            RowLamp.Turning when !row.Locked => Live,
            _               => Asleep,
        });
        WriteName(line, row);
        line.Name.Foreground = Frozen(row.InGame && !row.Locked ? Ink : Faint);

        // Out of the rotation, marked the way the player chose for the previews.
        // A notification lifts the fade and gives the lamp back: whoever is
        // being held is the pilot to find, in the rotation or out of it.
        var marked = row.SittingOut && row.Alert is null && row.Lamp == RowLamp.Out;
        line.Content.Opacity = marked ? Skipped.Share : 1;
        line.Cross.Visibility = marked && Skipped.Cross ? Visibility.Visible : Visibility.Collapsed;
        line.Lamp.Visibility = marked && Skipped.Cross ? Visibility.Hidden : Visibility.Visible;
        line.Name.TextDecorations = row.SittingOut && Skipped.Strike ? TextDecorations.Strikethrough : null;

        WriteStack(line, row);

        if (line.Said != row.Readings)
        {
            line.Said = row.Readings;
            ReadingText.Write(line.Readings, row.Readings, "  ");
        }
        line.ReadingsChip.Background = Frozen(row.Alert is not null && !row.Readings.Quiet ? ChipFill : Colors.Transparent);

        line.Meter.Visibility = row.Meter is null ? Visibility.Collapsed : Visibility.Visible;
        if (row.Meter is { } reading) line.Meter.Set(reading);

        // The solar system, faded in when it changes. Text set only when it
        // actually differs, so the fade fires on a jump, not on every repaint.
        // The column stays when it is not known: an empty column, not a gap
        // that closes and moves the name.
        var hasSystem = row.System.Length > 0;
        line.System.Visibility = hasSystem ? Visibility.Visible : Visibility.Hidden;
        if (hasSystem && line.System.Text != row.System)
        {
            line.System.Text = row.System;
            FadeIn(line.System);
        }
        else if (!hasSystem && line.System.Text.Length > 0)
        {
            line.System.Text = "";
        }

        // SKIP. Shown for a client that outranks the tool - a hotkey cannot
        // bring it forward, only a mouse click can. The word is read each time:
        // the language may have changed since the line was made.
        line.Skip.Visibility = row.Locked ? Visibility.Visible : Visibility.Collapsed;
        if (row.Locked) line.SkipWord.Text = Localization.L.T("Skip").ToUpperInvariant();

        // The alert bar, across the whole line, in the rule's own colour. A
        // line lit is as far as the game may move this window: colour, word,
        // numbers, never geometry.
        Ground(line);

        // Who this is, in the colour their preview already wears - the same
        // "logi are yellow, damage is red" the groups page sets, rather than a
        // second palette that would have to explain which of the two wins.
        line.Band.Background = Frozen(row.Role);

        WriteActive(line);
    }

    /// <summary>What lies under a line's words: its alert, the pointer's lift, or nothing.</summary>
    private void Ground(Line line) =>
        line.Root.Background = Frozen(line.Row.Alert is { } colour ? Lit(colour) : line.Hot && !_reordering ? Lift : Colors.Transparent);

    /// <summary>
    /// The name, and after it the word a tile's caption carries for a window
    /// something is wrong with - "(disconnected)", "(not responding)" - red for
    /// a lost server, quiet otherwise. Cut short with the name when there is no
    /// room: the lamp has already said the worst of it.
    /// </summary>
    private static void WriteName(Line line, CompactRow row)
    {
        var named = (row.Name, row.Note, row.Trouble);
        if (line.Named == named) return;
        line.Named = named;

        if (row.Note.Length == 0)
        {
            line.Name.Text = row.Name;
            return;
        }

        line.Name.Inlines.Clear();
        line.Name.Inlines.Add(new System.Windows.Documents.Run(row.Name));
        line.Name.Inlines.Add(new System.Windows.Documents.Run($" ({row.Note})")
        {
            Foreground = Frozen(row.Trouble == RowTrouble.Dropped ? Danger : Faint),
            FontWeight = FontWeights.Normal,
        });
    }

    /// <summary>
    /// The system's little arrival: a quarter-second fade, in place, so a jump
    /// reads as a change and not a flicker. Simple on purpose - one element, no
    /// storyboard to keep alive.
    /// </summary>
    private static void FadeIn(UIElement element)
    {
        var ease = new Duration(TimeSpan.FromMilliseconds(220));
        element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, ease));
    }

    /// <summary>The most bars the stack draws on a line; past it, the bars are what fits and the word stays.</summary>
    private const int MostBars = 6;

    /// <summary>The stack on its side: a bar per live notification, the top one's word, on its plate.</summary>
    private void WriteStack(Line line, CompactRow row)
    {
        var marks = row.Stack ?? Array.Empty<Color>();

        if (row.Word.Length == 0 || marks.Count == 0)
        {
            line.Plate.Visibility = Visibility.Collapsed;
            line.Marks = Array.Empty<Color>();
            return;
        }

        if (line.Word.Text != row.Word) line.Word.Text = row.Word;
        if (line.Plate.Visibility == Visibility.Visible && marks.SequenceEqual(line.Marks)) return;

        line.Marks = marks.ToArray();

        // One bar fewer when there are more than fit, and "+N" in its place - the
        // tile's own way of saying "and more", in the same room six bars take.
        var over = marks.Count > MostBars;
        line.Bars.Children.Clear();
        foreach (var colour in marks.Take(over ? MostBars - 2 : MostBars))
        {
            line.Bars.Children.Add(new Rectangle
            {
                Width = 3, Height = 12,
                Fill = Frozen(colour),
                Margin = new Thickness(0, 0, 2, 0),
            });
        }
        if (over)
        {
            line.Bars.Children.Add(new TextBlock
            {
                Text = "+" + (marks.Count - (MostBars - 2)).ToString(System.Globalization.CultureInfo.InvariantCulture),
                FontSize = Controls.Ui.MarkSize,
                FontWeight = FontWeights.Bold,
                Foreground = Frozen(Colors.White),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(1, 0, 0, 0),
            });
        }
        line.Bars.Margin = new Thickness(0, 0, 3, 0);

        // Dark enough for white letters whatever the colour is, and still that
        // colour: solid under the word, gone by the left edge.
        var top = marks[0];
        var solid = Color.FromArgb(240, (byte)(top.R * 0.7), (byte)(top.G * 0.7), (byte)(top.B * 0.7));
        line.Plate.Background = PlateOf(solid);
        line.Plate.Visibility = Visibility.Visible;
    }

    private static readonly Dictionary<Color, Brush> Plates = new();

    private static Brush PlateOf(Color solid)
    {
        if (Plates.TryGetValue(solid, out var brush)) return brush;

        var plate = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        plate.GradientStops.Add(new GradientStop(Color.FromArgb(0, solid.R, solid.G, solid.B), 0));
        plate.GradientStops.Add(new GradientStop(solid, 0.3));
        plate.GradientStops.Add(new GradientStop(solid, 1));
        plate.Freeze();

        Plates[solid] = plate;
        return plate;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        _self = new WindowInteropHelper(this).Handle;
        ApplyExtendedStyles();
    }

    private void ApplyExtendedStyles()
    {
        if (_self == IntPtr.Zero) return;

        var ex = NativeMethods.GetWindowLongW(_self, NativeMethods.GWL_EXSTYLE);

        // The same two flags every overlay here wears: never take the
        // foreground from the game, never appear in Alt-Tab.
        ex |= NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TOOLWINDOW;

        // And the third, only while locked. Input routing skips a window that
        // is transparent as well as layered before a message is sent, which is
        // what puts the click into the game rather than into this.
        if (ClickThrough) ex |= NativeMethods.WS_EX_TRANSPARENT;
        else ex &= ~NativeMethods.WS_EX_TRANSPARENT;

        NativeMethods.SetWindowLongW(_self, NativeMethods.GWL_EXSTYLE, ex);
    }

    // ---- a line dragged to a new place in its group ----------------------------
    //
    // The order of the lines is the order of the rotation, so dragging one is
    // setting who the keys step to next - the same thing the groups page does
    // with its cards, done where the pilots are already in front of the player.
    // The left button, because the right one moves the whole list. Within its
    // group only: a pilot dragged out of one rotation into another is a change
    // of membership, and that is the groups page's job.

    /// <summary>Every press starts clean: one that came up outside the window must not turn the next one into a drag.</summary>
    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonDown(e);
        if (!_reordering) _pressed = null;
    }

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        base.OnPreviewMouseMove(e);

        if (_pressed is not { } line || e.LeftButton != MouseButtonState.Pressed || ClickThrough) return;

        var at = e.GetPosition(this);
        if (!_reordering)
        {
            if (Math.Abs(at.Y - _pressedAt.Y) < ReorderSlop) return;
            if (line.Section.Length == 0) return;

            _reordering = true;
            line.Root.Opacity = 0.55;
            foreach (var other in _lines.Values) Ground(other);
            Hovered?.Invoke(null, Rect.Empty);
            CaptureMouse();
        }

        // The group's lines as they stand, the dragged one among them; it goes
        // in front of the first other line whose middle is below the pointer.
        var group = SectionLines(line.Section);
        var others = group.Where(l => l != line).ToList();
        if (others.Count == 0) return;

        var before = others.FirstOrDefault(l =>
        {
            var top = l.Root.TranslatePoint(new Point(0, 0), this).Y;
            return at.Y < top + l.Root.ActualHeight / 2;
        });

        var first = _rows.Children.IndexOf(group[0].Root);
        var slot = before is null
            ? first + others.Count
            : first + others.IndexOf(before);

        var now = _rows.Children.IndexOf(line.Root);
        if (now == slot) return;

        _rows.Children.Remove(line.Root);
        _rows.Children.Insert(slot, line.Root);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!_reordering) { _pressed = null; return; }

        var line = _pressed!;
        EndReorder();

        var order = SectionLines(line.Section).Select(l => l.Row.Key).ToList();
        Diagnostics.DevLog.Note("list", $"lines of {line.SectionName} dragged: {line.Row.Key} -> {string.Join(", ", order)}");
        Reordered?.Invoke(line.Section, order);
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);

        // Taken away mid-drag - another window, a key: the order the data has
        // stands, and the next frame puts the lines back in it.
        if (_reordering) CancelReorder();
    }

    /// <summary>The lines of one group in the order the list shows them now.</summary>
    private List<Line> SectionLines(string section) =>
        _rows.Children.OfType<Border>()
            .Select(root => _lines.Values.FirstOrDefault(l => l.Root == root))
            .Where(l => l is not null && l.Section == section)
            .Select(l => l!)
            .ToList();

    private void EndReorder()
    {
        if (_pressed is { } line) line.Root.Opacity = 1;
        _reordering = false;
        _pressed = null;
        if (IsMouseCaptured) ReleaseMouseCapture();
    }

    private void CancelReorder()
    {
        if (!_reordering) { _pressed = null; return; }
        Diagnostics.DevLog.Note("list", "line drag called off");
        EndReorder();
    }

    // ---- dragging, in the same vocabulary the previews use --------------------

    /// <summary>
    /// The wheel sets how wide the list is. Names are trimmed into whatever it
    /// is, so this is the dial for "my pilots have long names" - and it is the
    /// hand moving the geometry, which is the only thing allowed to.
    /// </summary>
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);

        var wanted = Math.Clamp(Width + (e.Delta > 0 ? WidthStep : -WidthStep), Narrowest, Widest);
        if (Math.Abs(wanted - Width) < 0.5) return;

        Width = wanted;
        Replan();
        Moved?.Invoke();
        e.Handled = true;
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonDown(e);
        _dragOrigin = PointToScreen(e.GetPosition(this));
        _dragging = false;

        // Tracked apart from where the window ends up, so a snap correction is
        // not folded back into the drag - otherwise a window pulled out of a
        // magnet drifts by the width of every correction it ever took.
        if (NativeMethods.GetWindowRect(_self, out var start))
            _unsnappedDevice = new Point(start.Left, start.Top);

        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (e.RightButton != MouseButtonState.Pressed || !IsMouseCaptured) return;

        var now = PointToScreen(e.GetPosition(this));
        var dx = now.X - _dragOrigin.X;
        var dy = now.Y - _dragOrigin.Y;

        if (!_dragging && Math.Abs(dx) < 4 && Math.Abs(dy) < 4) return;

        _dragging = true;
        _dragOrigin = now;

        if (!NativeMethods.GetWindowRect(_self, out var current)) return;

        _unsnappedDevice.X += dx;
        _unsnappedDevice.Y += dy;

        var proposed = new Rect(_unsnappedDevice.X, _unsnappedDevice.Y, current.Width, current.Height);
        var neighbours = SnapNeighbours?.Invoke(this) ?? Array.Empty<Rect>();
        var landing = SnapEngine.Snap(proposed, neighbours, WorkAreaDevice(), bleed: BorderBleedDevice());

        NativeMethods.MoveTo(_self, (int)Math.Round(landing.X), (int)Math.Round(landing.Y));
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonUp(e);
        if (IsMouseCaptured) ReleaseMouseCapture();

        if (_dragging)
        {
            SyncPositionFromDevice();
            Moved?.Invoke();
        }

        _dragging = false;
        e.Handled = true;
    }

    /// <summary>Work area of the monitor under this window, in device pixels.</summary>
    private Rect? WorkAreaDevice()
    {
        if (_self == IntPtr.Zero) return null;
        if (!NativeMethods.TryGetWorkArea(_self, out var area)) return null;
        return new Rect(area.Left, area.Top, area.Width, area.Height);
    }

    /// <summary>
    /// Work area of the monitor this list is on, in the units Left and Top are
    /// in; null before the list has a window. What opens beside the list - a
    /// pilot's mirror - is kept inside this, not inside the main monitor.
    /// </summary>
    public Rect? WorkArea()
    {
        if (WorkAreaDevice() is not { } device) return null;
        if (PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice is not { } transform) return null;
        return new Rect(transform.Transform(device.TopLeft), transform.Transform(device.BottomRight));
    }

    /// <summary>
    /// Dragging moves the window with SetWindowPos, which leaves WPF's Left and
    /// Top holding the pre-drag values. Copy the real position back so the saved
    /// place is where the list actually is.
    /// </summary>
    private void SyncPositionFromDevice()
    {
        if (!NativeMethods.GetWindowRect(_self, out var rect)) return;
        if (PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice is not { } transform) return;

        var topLeft = transform.Transform(new Point(rect.Left, rect.Top));
        Left = topLeft.X;
        Top  = topLeft.Y;
    }

    private static readonly Dictionary<Color, Brush> Brushes = new();

    private static Brush Frozen(Color colour)
    {
        if (Brushes.TryGetValue(colour, out var brush)) return brush;

        brush = new SolidColorBrush(colour);
        brush.Freeze();
        Brushes[colour] = brush;
        return brush;
    }
}
