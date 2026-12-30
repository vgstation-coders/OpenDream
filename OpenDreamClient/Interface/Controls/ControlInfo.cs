using System.Linq;
using System.Numerics;
using OpenDreamShared.Network.Messages;
using OpenDreamClient.Input;
using OpenDreamClient.Interface.Controls.UI;
using OpenDreamShared.Interface.Descriptors;
using OpenDreamClient.Interface.Html;
using OpenDreamShared.Dream;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;
using Robust.Shared.Network;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace OpenDreamClient.Interface.Controls;

[Virtual]
internal class InfoPanel : Control {
    public string PanelName { get; }

    protected InfoPanel(string name) {
        PanelName = name;
        TabContainer.SetTabTitle(this, name);
    }

    public virtual void UpdateElementDescriptor(ControlDescriptorInfo descriptor) {
    }
}

/// <summary>
/// A pane shown as a tab among the stat panels (pane-tabs). Its tab is highlighted while there's text in the pane that
/// was output since the player last had it on top, and flashes when the game flashes the pane.
/// </summary>
internal sealed class PaneTab : InfoPanel {
    public readonly string PaneId;

    /// <summary>Whether its tab is drawn highlighted now. A flash takes a second, and is highlighted for half of it.</summary>
    public bool IsHighlighted => (_flashTime < _flashDuration) ? _flashTime % 1f < 0.5f : _unread;

    private bool OnTop => Parent is TabContainer tabs && tabs.CurrentTab == GetPositionInParent();

    private bool _unread;
    private float _flashTime;
    private float _flashDuration;

    public PaneTab(string paneId, string title, Control pane) : base(title) {
        PaneId = paneId;
        pane.Orphan(); // A pane is shown in one place at a time, like in a CHILD
        AddChild(pane);
    }

    /// <summary>The tab that shows the pane this control is, or is in, if any</summary>
    public static PaneTab? Showing(Control control) {
        for (var parent = control.Parent; parent != null; parent = parent.Parent) {
            if (parent is PaneTab tab)
                return tab;
        }

        return null;
    }

    /// <summary>Highlights the tab until it's on top, unless it already is</summary>
    public void MarkUnread() {
        _unread = !OnTop;
    }

    /// <summary>Flashes the tab until it's on top, or this many times if it already is</summary>
    public void Flash(int times) {
        _flashTime = 0f;
        _flashDuration = OnTop ? times : float.PositiveInfinity;
    }

    /// <summary>Not in FrameUpdate(), which a tab that isn't on top doesn't get</summary>
    public void UpdateHighlight(float deltaSeconds) {
        _flashTime += deltaSeconds;
        if (!OnTop)
            return;

        _unread = false;
        if (float.IsPositiveInfinity(_flashDuration))
            _flashDuration = 0f;
    }
}

internal sealed class StatPanel : InfoPanel {
    public const string StyleClassDMFStat = "DMFStat";

    private sealed class StatEntry {
        public readonly RichTextLabel NameLabel = new() {
            VerticalAlignment = VAlignment.Top,
            StyleClasses = { StyleClassDMFStat }
        };

        /// <summary>The value, after its icon if it's an atom. A click on either clicks the atom.</summary>
        public readonly BoxContainer ValueCell;

        private readonly RichTextLabel _valueLabel = new() {
            VerticalAlignment = VAlignment.Top,
            HorizontalExpand = true,
            StyleClasses = { StyleClassDMFStat }
        };
        private readonly StatIcon _valueIcon = new();
        private readonly ControlInfo _owner;
        private readonly IEntitySystemManager _entitySystemManager;
        private readonly FormattedMessage _nameText = new();
        private readonly FormattedMessage _valueText = new();
        private string _name = string.Empty;
        private string _value = string.Empty;
        private string? _atomRef;
        private Color _textColor = DreamStylesheet.DefaultTextColor;

        public StatEntry(ControlInfo owner, IEntitySystemManager entitySystemManager) {
            _owner = owner;
            _entitySystemManager = entitySystemManager;

            // TODO: Change color when the mouse is hovering (if clickable)
            //       I couldn't find a way to do this without recreating the FormattedMessage
            ValueCell = new BoxContainer {
                Orientation = BoxContainer.LayoutOrientation.Horizontal,
                MouseFilter = MouseFilterMode.Stop,
                Children = { _valueIcon, _valueLabel }
            };
            ValueCell.OnKeyBindDown += OnKeyBindDown;
            ValueCell.OnMouseEntered += _ => _owner.Window?.SetStatus(_atomRef != null ? _valueText.ToString() : string.Empty);
            ValueCell.OnMouseExited += _ => _owner.Window?.SetStatus(string.Empty);
            if (DreamStylesheet.SkinTextColor(_owner.InfoDescriptor.TextColor.Value) is { } skinColor) {
                _textColor = skinColor;
            }
        }

        public void Clear() {
            _atomRef = null;
            _valueIcon.SetAppearance(0);
            _nameText.Clear();
            _valueText.Clear();

            NameLabel.SetMessage(_nameText);
            _valueLabel.SetMessage(_valueText);
        }

        public void SetTextColor(Color textColor) {
            if (_textColor == textColor)
                return;

            _textColor = textColor;
            UpdateLabels();
        }

        /// <summary>Writes its text again in the theme's colors, which the text holds from when it was written</summary>
        public void ApplyTheme(Color textColor) {
            _textColor = textColor;
            UpdateLabels();
        }

        public void SetLabels(string name, string value, string? atomRef, uint appearanceId) {
            // TODO: Tabs should align with each other.
            //       Probably should be done by RT, but it just ignores them currently.
            _name = name.Replace("\t", "    ");
            _value = value.Replace("\t", "    ");
            _atomRef = atomRef;
            _valueIcon.SetAppearance(appearanceId);

            UpdateLabels();
        }

        private void UpdateLabels() {
            _nameText.Clear();
            _valueText.Clear();

            // Use the default color and font. The theme greys the names, as Space Station 14 does.
            _nameText.PushColor(DreamStylesheet.IsNanotrasen ? NanotrasenStylesheet.SubtextColor : _textColor);
            _valueText.PushColor(_textColor);
            _nameText.PushTag(new MarkupNode("font", null, null));
            _valueText.PushTag(new MarkupNode("font", null, null));

            if (_owner.InfoDescriptor.AllowHtml.Value) {
                // TODO: Look into using RobustToolbox's markup parser once it's customizable enough
                HtmlParser.Parse(_name, _nameText);
                HtmlParser.Parse(_value, _valueText);
            } else {
                _nameText.AddText(_name);
                _valueText.AddText(_value);
            }

            NameLabel.SetMessage(_nameText);
            _valueLabel.SetMessage(_valueText);
        }

        private void OnKeyBindDown(GUIBoundKeyEventArgs e) {
            if (e.Function != EngineKeyFunctions.Use && e.Function != OpenDreamKeyFunctions.MouseMiddle &&
                e.Function != EngineKeyFunctions.TextCursorSelect)
                return;
            if (_atomRef == null)
                return;
            if (!_entitySystemManager.TryGetEntitySystem(out MouseInputSystem? mouseInputSystem))
                return;

            e.Handle();
            mouseInputSystem.HandleStatClick(_atomRef, e.Function == EngineKeyFunctions.UIRightClick, e.Function == OpenDreamKeyFunctions.MouseMiddle);
        }
    }

    private readonly ControlInfo _owner;
    private readonly IEntitySystemManager _entitySystemManager;
    private readonly GridContainer _grid;
    private readonly List<StatEntry> _entries = new();

    public StatPanel(ControlInfo owner, IEntitySystemManager entitySystemManager, string name) : base(name) {
        _owner = owner;
        _entitySystemManager = entitySystemManager;
        _grid = new() {
            Columns = 2
        };

        var scrollViewer = new ScrollContainer() {
            HScrollEnabled = false,
            Children = { _grid }
        };

        AddChild(scrollViewer);
    }

    public override void UpdateElementDescriptor(ControlDescriptorInfo descriptor) {
        base.UpdateElementDescriptor(descriptor);
        var textColor = DreamStylesheet.SkinTextColor(descriptor.TextColor.Value) ?? DreamStylesheet.DefaultTextColor;
        foreach (var entry in _entries) {
            entry.SetTextColor(textColor);
        }
    }

    /// <summary>Follows a change of the theme's colors, such as the text color the lines were written in</summary>
    public void ApplyTheme() {
        var textColor = DreamStylesheet.SkinTextColor(_owner.InfoDescriptor.TextColor.Value) ?? DreamStylesheet.DefaultTextColor;
        foreach (var entry in _entries) {
            entry.ApplyTheme(textColor);
        }
    }

    public void UpdateLines(List<(string Name, string Value, string? AtomRef, uint AppearanceId)> lines) {
        for (int i = 0; i < Math.Max(_entries.Count, lines.Count); i++) {
            var entry = GetEntry(i);

            if (i < lines.Count) {
                var line = lines[i];

                entry.SetLabels(line.Name, line.Value, line.AtomRef, line.AppearanceId);
            } else {
                entry.Clear();
            }
        }
    }

    private StatEntry GetEntry(int index) {
        // Expand the entries if there aren't enough
        if (_entries.Count <= index) {
            for (int i = _entries.Count; i <= index; i++) {
                var entry = new StatEntry(_owner, _entitySystemManager);

                _grid.AddChild(entry.NameLabel);
                _grid.AddChild(entry.ValueCell);
                _entries.Add(entry);
            }
        }

        return _entries[index];
    }
}

internal sealed partial class VerbPanel : InfoPanel {
    public const string StyleClassDMFVerb = "DMFVerb";
    public static readonly string DefaultVerbPanel = "Verbs"; // TODO: default_verb_category

    [Dependency] private IEntitySystemManager _entitySystemManager = default!;
    private readonly ClientVerbSystem? _verbSystem;

    /// <summary>The verb buttons: a <see cref="VerbPanelGrid"/> in a tab, or a <see cref="GridContainer"/> in a menu</summary>
    private readonly Container _grid;
    private readonly Dictionary<string, Button> _verbButtons = new();
    private readonly bool _inMenu;

    private Color _highlightColor;
    private Color? _textColor;

    /// <summary>How many verbs the panel has</summary>
    public int VerbCount => _verbButtons.Count;

    /// <param name="name">The panel's name, which is the category of its verbs</param>
    /// <param name="inMenu">Whether it goes in an <see cref="InfoVerbMenu"/>, which scrolls the panel itself</param>
    public VerbPanel(string name, bool inMenu = false) : base(name) {
        IoCManager.InjectDependencies(this);
        _entitySystemManager.TryGetEntitySystem(out _verbSystem);
        _inMenu = inMenu;

        if (inMenu) {
            // Two columns, filled one after the other, so the verbs read in order down each. Nothing between them, as
            // GridContainer puts the gap between columns between the rows instead, but doesn't make room for it there:
            // the last verbs of a long panel would be below where the menu stops scrolling.
            _grid = new GridContainer {
                Rows = 1,
                HSeparationOverride = 0,
                VSeparationOverride = 0,
                HorizontalExpand = true
            };

            AddChild(_grid);
            return;
        }

        var scrollContainer = new ScrollContainer {
            HScrollEnabled = false
        };

        _grid = new VerbPanelGrid {
            HorizontalAlignment = HAlignment.Left,
            VerticalAlignment = VAlignment.Top
        };

        scrollContainer.AddChild(_grid);
        AddChild(scrollContainer);
    }

    public override void UpdateElementDescriptor(ControlDescriptorInfo descriptor) {
        base.UpdateElementDescriptor(descriptor);

        _highlightColor = descriptor.HighlightColor.Value;
        _textColor = DreamStylesheet.SkinTextColor(descriptor.TextColor.Value);

        foreach (var child in _grid.Children) {
            if (child is not Button button)
                continue;

            button.Label.FontColorOverride = _textColor;
        }
    }

    public void RefreshVerbs(IEnumerable<(int, ClientObjectReference, VerbSystem.VerbInfo)> verbs) {
        var panelVerbs = verbs
            .Where(v => v.Item3.GetCategoryOrDefault(DefaultVerbPanel) == PanelName)
            .DistinctBy(v => v.Item3.Name) // Any number of objects can have the same verb
            .Order(_inMenu ? VerbNameComparer.IgnoreCaseInstance : VerbNameComparer.OrdinalInstance)
            .ToArray();

        // Before adding any, so that those are put in the right place
        var names = panelVerbs.Select(v => v.Item3.Name).ToHashSet();
        foreach (var name in _verbButtons.Keys) {
            if (names.Contains(name)) continue;

            _grid.RemoveChild(_verbButtons[name]);
            _verbButtons.Remove(name);
        }

        var gridIndex = 0;
        foreach (var (_, _, verbInfo) in panelVerbs) {
            if (!_verbButtons.ContainsKey(verbInfo.Name)) {
                var verbButton = _inMenu ? new InfoVerbRow(verbInfo.Name) : new Button { Text = verbInfo.Name };

                verbButton.Label.AddStyleClass(StyleClassDMFVerb);
                verbButton.Label.FontColorOverride = _textColor;

                if (_inMenu) {
                    // The theme draws it as a line of text that lights up on hover
                    verbButton.AddStyleClass(NanotrasenStylesheet.StyleClassRow);
                    verbButton.MinHeight = 25;
                    verbButton.HorizontalExpand = true;
                    verbButton.OnPressed += _ => _verbSystem?.ExecuteVerb(verbInfo.GetCommandName(), []);
                } else {
                    verbButton.Margin = new Thickness(2, 2, 2, 1);
                    verbButton.Label.Margin = new Thickness(3, 0, 9, 0); // Fits about as many verbs as BYOND does
                    verbButton.StyleBoxOverride = new StyleBoxEmpty();

                    verbButton.OnButtonDown += _ => {
                        _verbSystem?.ExecuteVerb(verbInfo.GetCommandName(), []);
                    };

                    verbButton.OnMouseEntered += _ => {
                        verbButton.Label.FontColorOverride = _highlightColor;
                    };

                    verbButton.OnMouseExited += _ => {
                        verbButton.Label.FontColorOverride = _textColor;
                    };
                }

                _verbButtons[verbInfo.Name] = verbButton;
                _grid.AddChild(verbButton);
                verbButton.SetPositionInParent(gridIndex);
            }

            gridIndex++;
        }

        if (_grid is GridContainer menuGrid)
            menuGrid.Rows = Math.Max(1, (panelVerbs.Length + 1) / 2);
    }
}

/// <summary>
/// A verb in a panel with a menu. A name too long for its column ends in an ellipsis, and shows whole in a tooltip.
/// </summary>
internal sealed class InfoVerbRow : Button {
    private const string Ellipsis = "…";

    private readonly string _name;

    public InfoVerbRow(string name) {
        _name = name;
        Text = name;
        ClipText = true;
        Label.Align = Label.AlignMode.Left;
    }

    protected override Vector2 ArrangeOverride(Vector2 finalSize) {
        var size = base.ArrangeOverride(finalSize);

        // Its label takes up no room of its own, so another text doesn't change the layout
        var text = Fit(Label.Width * UIScale);
        if (Text != text) {
            Text = text;
            ToolTip = (text == _name) ? null : _name;
        }

        return size;
    }

    /// <summary>The name, or as much of it as fits this many pixels with an ellipsis</summary>
    private string Fit(float width) {
        if (!Label.TryGetStyleProperty<Font>(Label.StylePropertyFont, out var font) || Measure(font, _name) <= width)
            return _name;

        width -= Measure(font, Ellipsis);
        var length = 0;
        foreach (var rune in _name.EnumerateRunes()) {
            width -= font.GetCharMetrics(rune, UIScale)?.Advance ?? 0;
            if (width < 0)
                break;

            length += rune.Utf16SequenceLength;
        }

        return _name[..length].TrimEnd() + Ellipsis;
    }

    private float Measure(Font font, string text) {
        return text.EnumerateRunes().Sum(rune => font.GetCharMetrics(rune, UIScale)?.Advance ?? 0);
    }
}

/// <summary>
/// The tabs of an INFO control. Lays out everything in them anew when the pane they're in is put back in a window,
/// and draws the highlighted ones (see <see cref="PaneTab"/>).
/// </summary>
/// <remarks>
/// What changes while a control is out of the window is never laid out: the UI manager drops the update, and takes
/// the control for one that's still waiting for it from then on. RT restyles what's put in a window, which has it all
/// laid out again, but not below a control with a stylesheet of its own, as these tabs have in a skin's colors.
/// </remarks>
internal sealed class InfoTabContainer : TabContainer {
    protected override void EnteredTree() {
        base.EnteredTree();
        InvalidateLayout(this);
    }

    private static void InvalidateLayout(Control control) {
        control.InvalidateMeasure();
        control.InvalidateArrange();
        foreach (var child in control.Children)
            InvalidateLayout(child);
    }

    protected override void FrameUpdate(FrameEventArgs args) {
        base.FrameUpdate(args);

        foreach (var child in Children) {
            if (child is PaneTab tab)
                tab.UpdateHighlight(args.DeltaSeconds);
        }
    }

    protected override void Draw(DrawingHandleScreen handle) {
        base.Draw(handle);

        if (!Children.Any(child => child is PaneTab { IsHighlighted: true }))
            return;

        // The engine draws every tab but the one on top in one color, so a highlighted one is drawn over its own
        var font = TryGetStyleProperty<Font>("font", out var styleFont) ? styleFont : UserInterfaceManager.ThemeDefaults.DefaultFont;
        foreach (var (child, bounds, content) in GetTabBoxes(font)) {
            if (child is not PaneTab { IsHighlighted: true })
                continue;

            handle.DrawRect(bounds, NanotrasenStylesheet.CheckedColor);

            var baseLine = content.TopLeft + new Vector2(0, font.GetAscent(UIScale));
            foreach (var rune in (GetTabTitle(child) ?? string.Empty).EnumerateRunes())
                baseLine.X += font.DrawChar(handle, rune, baseLine, UIScale, NanotrasenStylesheet.CheckedTextColor);
        }
    }

    /// <summary>
    /// Where the engine draws each tab and its title, in pixels. It has this in TabContainer.CalculateTabBoxes(), but to itself.
    /// </summary>
    private IEnumerable<(Control Child, UIBox2 Bounds, UIBox2 Content)> GetTabBoxes(Font font) {
        TryGetStyleProperty<StyleBox>(StylePropertyTabStyleBox, out var boxOnTop);
        TryGetStyleProperty<StyleBox>(StylePropertyTabStyleBoxInactive, out var boxBelow);

        var topLeft = Vector2.Zero;
        var rowHeight = 0f;
        for (var i = 0; i < ChildCount; i++) {
            if (!GetTabVisible(i))
                continue;

            var titleSize = new Vector2(0, font.GetHeight(UIScale));
            foreach (var rune in GetActualTabTitle(i).EnumerateRunes()) {
                if (font.TryGetCharMetrics(rune, UIScale, out var metrics))
                    titleSize.X += metrics.Advance;
            }

            var box = (i == CurrentTab) ? boxOnTop : boxBelow;
            var bounds = GetBounds();
            if (bounds.Right > PixelWidth) { // It goes on the next row
                topLeft = new Vector2(0, topLeft.Y + rowHeight);
                rowHeight = 0f;
                bounds = GetBounds();
            }

            yield return (GetChild(i), bounds, box?.GetContentBox(bounds, UIScale) ?? bounds);
            topLeft.X = bounds.Right;
            rowHeight = Math.Max(rowHeight, bounds.Height);

            UIBox2 GetBounds() => box?.GetEnvelopBox(topLeft, titleSize, UIScale) ?? UIBox2.FromDimensions(topLeft, titleSize);
        }
    }
}

/// <summary>
/// An info control's verb panels behind a menu, which isn't BYOND behaviour: a heading names the panel that's showing
/// and opens a menu of them all, and under it are that panel's verbs in alphabetical order, scrolling if they don't fit.
/// </summary>
internal sealed class InfoVerbMenu : BoxContainer {
    private readonly SortedDictionary<string, VerbPanel> _panels = new(StringComparer.OrdinalIgnoreCase);
    private readonly ContainerButton _heading;
    private readonly Label _title;
    private readonly ScrollContainer _scroll;

    /// <summary>
    /// Every panel, with all but the one showing hidden. They stay in the tree: one that changed while out of it
    /// wouldn't be laid out again when put back.
    /// </summary>
    private readonly BoxContainer _panelList;

    private readonly Popup _menu;
    private readonly BoxContainer _menuList;

    private VerbPanel? _shown;

    /// <summary>The panel the player or the game picked, which stays until it's gone</summary>
    private string? _picked;

    public InfoVerbMenu() {
        Orientation = LayoutOrientation.Vertical;

        _title = new Label {
            VAlign = Label.VAlignMode.Center,
            StyleClasses = { NanotrasenStylesheet.StyleClassHeading }
        };

        var arrow = new TextureRect {
            VerticalAlignment = VAlignment.Center,
            Margin = new Thickness(6, 0, 0, 0),
            StyleClasses = { NanotrasenStylesheet.StyleClassMenuArrow }
        };

        _heading = new ContainerButton {
            MinHeight = 34,
            Children = {
                new PanelContainer {
                    StyleClasses = { NanotrasenStylesheet.StyleClassHeading },
                    Children = {
                        new BoxContainer {
                            Orientation = LayoutOrientation.Horizontal,
                            Children = { _title, arrow }
                        }
                    }
                }
            }
        };

        _heading.OnPressed += _ => OpenMenu();
        // The stylesheet draws it in the heading's color, faded until the mouse is over the heading
        _heading.OnMouseEntered += _ => arrow.Modulate = Color.White;
        _heading.OnMouseExited += _ => arrow.Modulate = Color.White.WithAlpha(0.6f);
        arrow.Modulate = Color.White.WithAlpha(0.6f);

        _panelList = new BoxContainer {
            Orientation = LayoutOrientation.Vertical
        };

        _scroll = new ScrollContainer {
            HScrollEnabled = false,
            VerticalExpand = true,
            Margin = new Thickness(4, 6, 3, 6),
            Children = { _panelList }
        };

        AddChild(new PanelContainer {
            VerticalExpand = true,
            StyleClasses = { NanotrasenStylesheet.StyleClassPanel },
            Children = {
                new BoxContainer {
                    Orientation = LayoutOrientation.Vertical,
                    Children = {
                        _heading,
                        new PanelContainer {
                            MinHeight = 1,
                            StyleClasses = { NanotrasenStylesheet.StyleClassDivider }
                        },
                        _scroll
                    }
                }
            }
        });

        _menuList = new BoxContainer {
            Orientation = LayoutOrientation.Vertical,
            Margin = new Thickness(4)
        };

        _menu = new Popup {
            Children = {
                new PanelContainer {
                    StyleClasses = { "ContextMenuBackground" },
                    Children = {
                        new ScrollContainer {
                            HScrollEnabled = false,
                            Children = { _menuList }
                        }
                    }
                }
            }
        };

        _menu.OnPopupHide += () => _menu.Orphan();
    }

    public void Add(VerbPanel panel) {
        panel.Margin = new Thickness(0, 0, 4, 0); // Clear of the scroll bar
        panel.Visible = false;
        _panels.Add(panel.PanelName, panel);
        _panelList.AddChild(panel);
        Update();
    }

    /// <summary>
    /// Shows a panel the game picked with client.statpanel, if it's one of these and has verbs
    /// </summary>
    public void Pick(string name) {
        if (!_panels.TryGetValue(name, out var panel) || panel.VerbCount == 0)
            return;

        _picked = panel.PanelName;
        Update();
    }

    /// <summary>
    /// Shows the panel that was picked, or the first with verbs if it's gone
    /// </summary>
    public void Update() {
        var shown = (_picked != null && _panels.TryGetValue(_picked, out var picked) && picked.VerbCount > 0)
            ? picked
            : _panels.Values.FirstOrDefault(panel => panel.VerbCount > 0);

        if (shown != _shown) {
            if (_shown != null)
                _shown.Visible = false;
            if (shown != null)
                shown.Visible = true;

            _shown = shown;
            _scroll.SetScrollValue(Vector2.Zero);
        }

        _title.Text = shown?.PanelName ?? VerbPanel.DefaultVerbPanel;
    }

    /// <summary>
    /// Opens the menu of panels under the heading, with the one that's showing checked
    /// </summary>
    private void OpenMenu() {
        if (Root == null)
            return;

        _menuList.RemoveAllChildren();
        foreach (var panel in _panels.Values) {
            if (panel.VerbCount == 0)
                continue;

            var name = panel.PanelName;
            var nameLabel = new Label {
                Text = name,
                HorizontalExpand = true,
                VAlign = Label.VAlignMode.Center,
                StyleClasses = { NanotrasenStylesheet.StyleClassButtonText }
            };
            var countLabel = new Label {
                Text = panel.VerbCount.ToString(),
                VAlign = Label.VAlignMode.Center,
                StyleClasses = { NanotrasenStylesheet.StyleClassButtonCount }
            };

            // The menu closes when one is picked, so the checked one stays checked while it's open
            if (panel == _shown) {
                nameLabel.AddStyleClass(NanotrasenStylesheet.StyleClassCheckedLabel);
                countLabel.AddStyleClass(NanotrasenStylesheet.StyleClassCheckedLabel);
            }

            var entry = new ContainerButton {
                ToggleMode = true,
                Pressed = panel == _shown,
                MinHeight = 26,
                StyleClasses = { ContainerButton.StyleClassButton, NanotrasenStylesheet.StyleClassRow },
                Children = {
                    new BoxContainer {
                        Orientation = LayoutOrientation.Horizontal,
                        Children = { nameLabel, countLabel }
                    }
                }
            };

            entry.OnPressed += _ => {
                _picked = name;
                _menu.Close();
                Update();
            };

            _menuList.AddChild(entry);
        }

        if (_menuList.ChildCount == 0)
            return;

        var position = _heading.GlobalPosition + new Vector2(0, _heading.Size.Y + 2);
        var available = Root.Size.Y - position.Y - 10;
        _menuList.Measure(new Vector2(_heading.Size.X, float.PositiveInfinity));
        var height = Math.Min(_menuList.DesiredSize.Y + 2, Math.Max(available, 100f));

        Root.ModalRoot.AddChild(_menu);
        _menu.Open(UIBox2.FromDimensions(position, new Vector2(_heading.Size.X, height)));
    }

    protected override void ExitedTree() {
        base.ExitedTree();
        _menu.Close();
    }
}

public sealed partial class ControlInfo : InterfaceControl {
    public static readonly string StyleClassDMFInfo = "DMFInfo";

    public ControlDescriptorInfo InfoDescriptor => (ControlDescriptorInfo)ControlDescriptor;

    [Dependency] private IClientNetManager _netManager = default!;
    [Dependency] private IEntitySystemManager _entitySystemManager = default!;

    private PanelContainer _container;
    private TabContainer _tabControl;

    /// <summary>The verb menu, for a control with panel-style=menu. Null if it has tabs.</summary>
    private InfoVerbMenu? _verbMenu;
    private readonly Dictionary<string, StatPanel> _statPanels = new();
    private readonly SortedDictionary<string, VerbPanel> _verbPanels = new();

    /// <summary>The panes shown as tabs after the first stat panel (pane-tabs), in order</summary>
    private readonly List<PaneTab> _paneTabs = new();

    /// <summary>
    /// The panel on top. TabContainer only knows the index of its tab, which changes as panels come and go.
    /// </summary>
    private InfoPanel? _topPanel;

    /// <summary>
    /// Whether the game or the player chose the panel on top, rather than it being the first one
    /// </summary>
    private bool _topPanelChosen;

    /// <summary>
    /// The panel the game has set client.statpanel to, until it's on top. Games can do so before the Stat() that adds it.
    /// </summary>
    private string? _chosenPanel;

    private bool _defaultPanelSent;
    private bool _shownByGame;
    private (Color, Color?)? _tabTheme;

    public ControlInfo(ControlDescriptor controlDescriptor, ControlWindow window) : base(controlDescriptor, window) {
        IoCManager.InjectDependencies(this);
    }

    /// <summary>
    /// Whether it shows the panels BYOND would only show in the default info control, because the skin said which
    /// </summary>
    public bool ShowsPanelsOfItsOwn => InfoDescriptor.ShowStatPanels != null || InfoDescriptor.ShowVerbPanels != null;

    private bool ShowsStatPanels => (InfoDescriptor.ShowStatPanels?.Value ?? true) && _verbMenu == null;
    private bool ShowsVerbPanels => InfoDescriptor.ShowVerbPanels?.Value ?? true;

    protected override Control CreateUIElement() {
        _tabControl = new InfoTabContainer();
        _container = new PanelContainer {
            StyleClasses = { StyleClassDMFInfo }
        };

        if (InfoDescriptor.PanelStyle.Value.Equals("menu", StringComparison.OrdinalIgnoreCase)) {
            _verbMenu = new InfoVerbMenu();
            _container.AddChild(_verbMenu);
        } else {
            _container.AddChild(_tabControl);
        }

        _tabControl.OnTabChanged += OnSelectionChanged;

        return _container;
    }

    protected override void UpdateElementDescriptor() {
        base.UpdateElementDescriptor();

        _container.PanelOverride = (InfoDescriptor.TabBackgroundColor.Value != Color.Transparent)
            ? new StyleBoxFlat(InfoDescriptor.TabBackgroundColor.Value)
            : null;

        // The theme draws the panel itself, unless the skin colored it
        if (InfoDescriptor.BackgroundColor.Value != Color.Transparent)
            _tabControl.PanelStyleBoxOverride = new StyleBoxInfoPanel(InfoDescriptor.BackgroundColor.Value);
        else
            _tabControl.PanelStyleBoxOverride = DreamStylesheet.IsNanotrasen ? null : new StyleBoxInfoPanel(Color.White);
        _tabControl.TabFontColorOverride = (InfoDescriptor.TabTextColor.Value != Color.Transparent)
            ? InfoDescriptor.TabTextColor.Value
            : null;
        _tabControl.TabFontColorInactiveOverride = (InfoDescriptor.TabTextColor.Value != Color.Transparent)
            ? InfoDescriptor.TabTextColor.Value
            : null;
        UpdateTabTheme();
        UpdatePaneTabs();

        foreach (var panel in _statPanels.Values)
            panel.UpdateElementDescriptor(InfoDescriptor);
        foreach (var panel in _verbPanels.Values)
            panel.UpdateElementDescriptor(InfoDescriptor);
    }

    public override void ApplyTheme() {
        _tabTheme = null; // Its stylesheet is made again from the theme's
        UpdateTabTheme();

        foreach (var panel in _statPanels.Values)
            panel.ApplyTheme();
    }

    /// <summary>
    /// The default tabs are a light texture that tab-background-color can't recolor,
    /// so a skin that sets it gets flat tabs drawn in its colors instead
    /// </summary>
    private void UpdateTabTheme() {
        var tabBackground = InfoDescriptor.TabBackgroundColor.Value;
        var tabText = (InfoDescriptor.TabTextColor.Value != Color.Transparent) ? InfoDescriptor.TabTextColor.Value : (Color?)null;
        var theme = (tabBackground != Color.Transparent) ? (tabBackground, tabText) : ((Color, Color?)?)null;
        if (theme == _tabTheme)
            return;

        _tabTheme = theme;
        if (theme is { } t) {
            _tabControl.AddStyleClass(DreamStylesheet.StyleClassThemedTabs);
            _tabControl.Stylesheet = DreamStylesheet.Extend(DreamStylesheet.MakeThemedTabRule(t.Item1, t.Item2));
        } else {
            _tabControl.RemoveStyleClass(DreamStylesheet.StyleClassThemedTabs);
            _tabControl.Stylesheet = null;
        }
    }

    /// <summary>
    /// Shows the panes that pane-tabs names as tabs, after the first stat panel
    /// </summary>
    private void UpdatePaneTabs() {
        var paneIds = _verbMenu == null
            ? InfoDescriptor.PaneTabs.Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : [];
        if (paneIds.SequenceEqual(_paneTabs.Select(tab => tab.PaneId)))
            return;

        foreach (var tab in _paneTabs) {
            tab.RemoveAllChildren(); // The pane can go on to be shown elsewhere
            _tabControl.RemoveChild(tab);
        }

        _paneTabs.Clear();
        foreach (var paneId in paneIds) {
            if (!InterfaceManager.Windows.TryGetValue(paneId, out var pane))
                continue;

            var title = string.IsNullOrWhiteSpace(pane.Title) ? paneId : pane.Title;
            var tab = new PaneTab(paneId, title, pane.UIElement);
            _paneTabs.Add(tab);
            AddPanel(tab, Math.Min(_statPanels.Count, 1) + _paneTabs.Count - 1);
        }
    }

    public void RefreshVerbs(ClientVerbSystem verbSystem) {
        if (!ShowsVerbPanels)
            return;

        IEnumerable<(int, ClientObjectReference, VerbSystem.VerbInfo)> verbs = verbSystem.GetExecutableVerbs();

        foreach (var (_, _, verb) in verbs) {
            var category = verb.GetCategoryOrDefault(VerbPanel.DefaultVerbPanel);

            if (!HasVerbPanel(category)) {
                CreateVerbPanel(category);
            }
        }

        foreach (var panel in _verbPanels) {
            _verbPanels[panel.Key].RefreshVerbs(verbs);
        }

        _verbMenu?.Update();
    }

    public void SelectStatPanel(string statPanelName) {
        if (_verbMenu != null) {
            _verbMenu.Pick(statPanelName);
            return;
        }

        _chosenPanel = statPanelName;
        ShowTopPanel();
    }

    public void UpdateStatPanels(MsgUpdateStatPanels pUpdateStatPanels) {
        if (!ShowsStatPanels)
            return;

        //Remove any panels the packet doesn't contain
        foreach (KeyValuePair<string, StatPanel> existingPanel in _statPanels) {
            if (!pUpdateStatPanels.StatPanels.ContainsKey(existingPanel.Key)) {
                SetTab(0); // Its index has to stay within the tabs that are left
                _tabControl.RemoveChild(existingPanel.Value);
                _statPanels.Remove(existingPanel.Key);
            }
        }

        UpdateShownByGame();
        ShowTopPanel();

        foreach (var updatingPanel in pUpdateStatPanels.StatPanels) {
            if (!_statPanels.TryGetValue(updatingPanel.Key, out var panel)) {
                panel = CreateStatPanel(updatingPanel.Key);
            }

            panel.UpdateLines(updatingPanel.Value);
        }

        // Tell the server we're ready to receive data
        if (!_defaultPanelSent && _tabControl.ChildCount > 0)
            SendTopPanel();
    }

    public bool HasVerbPanel(string name) {
        return _verbPanels.ContainsKey(name);
    }

    public void CreateVerbPanel(string name) {
        var panel = new VerbPanel(name, inMenu: _verbMenu != null);
        panel.UpdateElementDescriptor(InfoDescriptor);
        _verbPanels.Add(name, panel);
        if (_verbMenu != null) {
            _verbMenu.Add(panel);
            UpdateShownByGame();
            return;
        }

        AddPanel(panel, _statPanels.Count + _paneTabs.Count + _verbPanels.Keys.TakeWhile(other => other != name).Count());
    }

    private StatPanel CreateStatPanel(string name) {
        var panel = new StatPanel(this, _entitySystemManager, name);
        // The theme lines it up with the names of its boxes
        panel.Margin = DreamStylesheet.IsNanotrasen ? new Thickness(8, 0) : new Thickness(20, 2);
        panel.UpdateElementDescriptor(InfoDescriptor);
        _statPanels.Add(name, panel);

        // The pane tabs go after the first
        var position = _statPanels.Count - 1;
        AddPanel(panel, position == 0 ? 0 : position + _paneTabs.Count);
        return panel;
    }

    private void AddPanel(InfoPanel panel, int position) {
        _tabControl.AddChild(panel);
        panel.SetPositionInParent(position);
        UpdateShownByGame();
        ShowTopPanel();
    }

    /// <summary>
    /// Puts the panel the game chose on top if it's there. Otherwise the one on top stays, or the first one replaces it
    /// if it's gone.
    /// </summary>
    private void ShowTopPanel() {
        if (_tabControl.ChildCount == 0)
            return;

        InfoPanel? top = null;
        if (_chosenPanel != null) {
            top = _statPanels.GetValueOrDefault(_chosenPanel)
                  ?? (InfoPanel?)_verbPanels.GetValueOrDefault(_chosenPanel)
                  ?? _paneTabs.Find(tab => tab.PanelName == _chosenPanel);
            if (top != null) {
                _chosenPanel = null;
                _topPanelChosen = true;
            }
        }

        // Verb panels can be there before the first stat panels, which go before them.
        // One that's only on top because it was the first gives way.
        if (top == null && _topPanel?.Parent == _tabControl && (_topPanelChosen || _topPanel is StatPanel))
            top = _topPanel;

        if (top == null) {
            top = (InfoPanel)_tabControl.GetChild(0);
            _topPanelChosen = false;
        }

        SetTab(top.GetPositionInParent());
        foreach (var panel in _tabControl.Children)
            panel.Visible = panel == top; // TabContainer only does this when the index changes

        if (top == _topPanel)
            return;

        _topPanel = top;
        if (_defaultPanelSent)
            SendTopPanel();
    }

    /// <summary>
    /// Changes the tab that's showing without taking it for the player's choice
    /// </summary>
    private void SetTab(int tabIndex) {
        _tabControl.OnTabChanged -= OnSelectionChanged;
        _tabControl.CurrentTab = tabIndex;
        _tabControl.OnTabChanged += OnSelectionChanged;
    }

    private void OnSelectionChanged(int tabIndex) {
        _topPanel = (InfoPanel)_tabControl.GetChild(tabIndex);
        _chosenPanel = null;
        _topPanelChosen = true;
        SendTopPanel();
    }

    /// <summary>
    /// Tells the server which panel to send the lines of
    /// </summary>
    private void SendTopPanel() {
        if (!ShowsStatPanels) // Another info control has them, and says which is on top
            return;

        _defaultPanelSent = true;
        _netManager.ClientSendMessage(new MsgSelectStatPanel { StatPanel = _topPanel!.PanelName });
    }

    /// <summary>
    /// Like BYOND, the game "shows" the info control once it has any stat or verb panels, and hides it when it has none.
    /// on-show and on-hide run on those changes, not when the control is created,
    /// so a skin can use them to put the info control's pane on screen only when there's something in it.
    /// </summary>
    private void UpdateShownByGame() {
        var shown = _statPanels.Count > 0 || _verbPanels.Count > 0;
        if (shown == _shownByGame)
            return;

        _shownByGame = shown;
        if (shown)
            OnShowEvent();
        else
            OnHideEvent();
    }

    public void OnShowEvent() {
        ControlDescriptorInfo controlDescriptor = (ControlDescriptorInfo)ControlDescriptor;
        if (!string.IsNullOrWhiteSpace(controlDescriptor.OnShowCommand.Value)) {
            InterfaceManager.RunCommand(controlDescriptor.OnShowCommand.AsRaw());
        }
    }

    public void OnHideEvent() {
        ControlDescriptorInfo controlDescriptor = (ControlDescriptorInfo)ControlDescriptor;
        if (!string.IsNullOrWhiteSpace(controlDescriptor.OnHideCommand.Value)) {
            InterfaceManager.RunCommand(controlDescriptor.OnHideCommand.AsRaw());
        }
    }
}

internal sealed class VerbNameComparer(StringComparison comparison) : IComparer<(int, ClientObjectReference, VerbSystem.VerbInfo)> {
    // Verbs are displayed alphabetically with uppercase coming first (BYOND behavior)
    public static VerbNameComparer OrdinalInstance = new(StringComparison.Ordinal);

    // Verbs are displayed alphabetically according to the user's culture
    public static VerbNameComparer CultureInstance = new(StringComparison.CurrentCulture);

    // Verbs are displayed alphabetically whatever their case, as a verb menu has them (not BYOND behavior)
    public static VerbNameComparer IgnoreCaseInstance = new(StringComparison.OrdinalIgnoreCase);

    public int Compare((int, ClientObjectReference, VerbSystem.VerbInfo) a,
        (int, ClientObjectReference, VerbSystem.VerbInfo) b) =>
        string.Compare(a.Item3.Name, b.Item3.Name, comparison);
}
