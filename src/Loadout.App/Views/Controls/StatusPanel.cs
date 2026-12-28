using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Loadout.Bay;
using Loadout.Core;

namespace Loadout.App.Controls;

/// <summary>
/// The panel at the top of a page: the kind's stripe and icon, the headline and
/// detail on one line each, and the progress while it is known. It keeps its height in every state, so
/// nothing below it moves. Narrator hears each new headline through the live region on it. A status with a
/// <see cref="PageStatus.Link"/> gets that link laid over the panel's end, the text stopping short of it, and a click on
/// it raises <see cref="LinkClicked"/>. A <see cref="PageStatus.SecondLink"/> stands left of it.
/// </summary>
[TemplatePart(Name = "PART_Headline", Type = typeof(TextBlock))]
[TemplatePart(Name = "PART_Detail", Type = typeof(TextBlock))]
[TemplatePart(Name = "PART_Link", Type = typeof(ButtonBase))]
[TemplatePart(Name = "PART_SecondLink", Type = typeof(ButtonBase))]
public sealed class StatusPanel : Control
{
    /// <summary>Raised, bubbling, when the status's link is clicked; its source is the panel, whose <see cref="Status"/> names the link.</summary>
    public static readonly RoutedEvent LinkClickedEvent = EventManager.RegisterRoutedEvent(
        nameof(LinkClicked), RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(StatusPanel));

    public static readonly DependencyProperty StatusProperty = DependencyProperty.Register(
        nameof(Status), typeof(PageStatus), typeof(StatusPanel),
        new PropertyMetadata(null, (d, _) => ((StatusPanel)d).OnStatusChanged()));

    private static readonly DependencyPropertyKey HasLinkKey = DependencyProperty.RegisterReadOnly(
        nameof(HasLink), typeof(bool), typeof(StatusPanel), new PropertyMetadata(false));

    public static readonly DependencyProperty HasLinkProperty = HasLinkKey.DependencyProperty;

    private static readonly DependencyPropertyKey HasSecondLinkKey = DependencyProperty.RegisterReadOnly(
        nameof(HasSecondLink), typeof(bool), typeof(StatusPanel), new PropertyMetadata(false));

    public static readonly DependencyProperty HasSecondLinkProperty = HasSecondLinkKey.DependencyProperty;

    // Between the two links.
    private const double LinkGap = 8;

    // The room the link takes besides itself: its margin at the panel's end, and a gap before it.
    private const double LinkRoom = 24 + 16;

    // The link is a plain button: 14 px of padding and a 1 px edge on each side, 80 px at least.
    private const double LinkPadding = (14 + 1) * 2;

    private const double LinkMinWidth = 80;

    private static readonly DependencyPropertyKey KindKey = DependencyProperty.RegisterReadOnly(
        nameof(Kind), typeof(StatusKind), typeof(StatusPanel), new PropertyMetadata(StatusKind.Idle));

    private static readonly DependencyPropertyKey ShowsProgressKey = DependencyProperty.RegisterReadOnly(
        nameof(ShowsProgress), typeof(bool), typeof(StatusPanel), new PropertyMetadata(false));

    private static readonly DependencyPropertyKey IsIndeterminateKey = DependencyProperty.RegisterReadOnly(
        nameof(IsIndeterminate), typeof(bool), typeof(StatusPanel), new PropertyMetadata(false));

    private static readonly DependencyPropertyKey ProgressKey = DependencyProperty.RegisterReadOnly(
        nameof(Progress), typeof(double), typeof(StatusPanel), new PropertyMetadata(0.0));

    private static readonly DependencyPropertyKey ShowsOverallKey = DependencyProperty.RegisterReadOnly(
        nameof(ShowsOverall), typeof(bool), typeof(StatusPanel), new PropertyMetadata(false));

    private static readonly DependencyPropertyKey OverallProgressKey = DependencyProperty.RegisterReadOnly(
        nameof(OverallProgress), typeof(double), typeof(StatusPanel), new PropertyMetadata(0.0));

    public static readonly DependencyProperty ShowsOverallProperty = ShowsOverallKey.DependencyProperty;

    public static readonly DependencyProperty OverallProgressProperty = OverallProgressKey.DependencyProperty;

    /// <summary>True when the status has a line and a thin bar for its whole batch: the panel is then 88 px.</summary>
    public bool ShowsOverall => (bool)GetValue(ShowsOverallProperty);

    public double OverallProgress => (double)GetValue(OverallProgressProperty);

    private static readonly DependencyPropertyKey PercentTextKey = DependencyProperty.RegisterReadOnly(
        nameof(PercentText), typeof(string), typeof(StatusPanel), new PropertyMetadata(""));

    public static readonly DependencyProperty KindProperty = KindKey.DependencyProperty;

    public static readonly DependencyProperty ShowsProgressProperty = ShowsProgressKey.DependencyProperty;

    public static readonly DependencyProperty IsIndeterminateProperty = IsIndeterminateKey.DependencyProperty;

    public static readonly DependencyProperty ProgressProperty = ProgressKey.DependencyProperty;

    public static readonly DependencyProperty PercentTextProperty = PercentTextKey.DependencyProperty;

    private static readonly DependencyPropertyKey DetailWrapsKey = DependencyProperty.RegisterReadOnly(
        nameof(DetailWraps), typeof(bool), typeof(StatusPanel), new PropertyMetadata(false));

    public static readonly DependencyProperty DetailWrapsProperty = DetailWrapsKey.DependencyProperty;

    private static readonly DependencyPropertyKey HasThirdLineKey = DependencyProperty.RegisterReadOnly(
        nameof(HasThirdLine), typeof(bool), typeof(StatusPanel), new PropertyMetadata(false));

    public static readonly DependencyProperty HasThirdLineProperty = HasThirdLineKey.DependencyProperty;

    public static readonly DependencyProperty EndSpaceProperty = DependencyProperty.Register(
        nameof(EndSpace), typeof(double), typeof(StatusPanel), new PropertyMetadata(0.0, (d, _) => ((StatusPanel)d).ApplyEndSpace()));

    private TextBlock? _headline;
    private TextBlock? _detail;
    private ButtonBase? _link;
    private ButtonBase? _secondLink;
    private string _linkShown = "";

    static StatusPanel()
    {
        FocusableProperty.OverrideMetadata(typeof(StatusPanel), new FrameworkPropertyMetadata(false));
    }

    public StatusPanel()
    {
        SizeChanged += (_, _) => UpdateToolTip();
    }

    public PageStatus? Status
    {
        get => (PageStatus?)GetValue(StatusProperty);
        set => SetValue(StatusProperty, value);
    }

    /// <summary>The status's kind, for the template's triggers.</summary>
    public StatusKind Kind => (StatusKind)GetValue(KindProperty);

    /// <summary>True while the status carries a percent, known or not.</summary>
    public bool ShowsProgress => (bool)GetValue(ShowsProgressProperty);

    public bool IsIndeterminate => (bool)GetValue(IsIndeterminateProperty);

    public double Progress => (double)GetValue(ProgressProperty);

    /// <summary>"62%", or empty while how far is not known.</summary>
    public string PercentText => (string)GetValue(PercentTextProperty);

    /// <summary>True when the detail is longer than its line: it wraps to a second one, and the panel grows to 84 px.</summary>
    public bool DetailWraps => (bool)GetValue(DetailWrapsProperty);

    /// <summary>
    /// True when two lines cut the detail beside the way to a bigger OPL partition, or back from there, which are the longest links there are, in a small window: what
    /// else helps stands at its end. So does when to switch off a PS2 whose Loadout Bay doesn't answer (<see cref="BaySearch.OnButSilent"/>). The panel is then
    /// 102 px.
    /// </summary>
    public bool HasThirdLine => (bool)GetValue(HasThirdLineProperty);

    /// <summary>Room the text leaves free at the panel's right end for something laid over it, such as a link; 0 for none.</summary>
    public double EndSpace
    {
        get => (double)GetValue(EndSpaceProperty);
        set => SetValue(EndSpaceProperty, value);
    }

    /// <summary>True while the status has a link, which the template shows at the panel's end.</summary>
    public bool HasLink => (bool)GetValue(HasLinkProperty);

    /// <summary>True while it has a second one, left of the first.</summary>
    public bool HasSecondLink => (bool)GetValue(HasSecondLinkProperty);

    public event RoutedEventHandler LinkClicked
    {
        add => AddHandler(LinkClickedEvent, value);
        remove => RemoveHandler(LinkClickedEvent, value);
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (_detail is not null)
        {
            _detail.SizeChanged -= Detail_OnSizeChanged;
        }

        if (_headline is not null)
        {
            _headline.SizeChanged -= Headline_OnSizeChanged;
        }

        _headline = GetTemplateChild("PART_Headline") as TextBlock;
        if (_headline is not null)
        {
            _headline.SizeChanged += Headline_OnSizeChanged;
        }

        _detail = GetTemplateChild("PART_Detail") as TextBlock;
        if (_detail is not null)
        {
            _detail.SizeChanged += Detail_OnSizeChanged;
        }

        if (_link is not null)
        {
            _link.Click -= Link_OnClick;
        }

        _link = GetTemplateChild("PART_Link") as ButtonBase;
        if (_link is not null)
        {
            _link.Click += Link_OnClick;
        }

        if (_secondLink is not null)
        {
            _secondLink.Click -= SecondLink_OnClick;
        }

        _secondLink = GetTemplateChild("PART_SecondLink") as ButtonBase;
        if (_secondLink is not null)
        {
            _secondLink.Click += SecondLink_OnClick;
        }

        ApplyEndSpace();
        FitHeadline();
        UpdateToolTip();
    }

    // The headline's line got wider or narrower: its text is fitted to it again.
    private void Headline_OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged)
        {
            FitHeadline();
            UpdateToolTip();
        }
    }

    // The headline, shortened in its middle where it is too long for its line: what happened, at its
    // end or its start, stays, and a long card's or game's name in the middle is cut; the tooltip and UI Automation have it whole.
    private void FitHeadline()
    {
        if (_headline is null)
        {
            return;
        }

        var headline = Status?.Headline ?? "";
        var probe = TextProbe.Like(_headline);
        _headline.Text = _headline.ActualWidth > 0 ? HeadlineFit.Middle(headline, _headline.ActualWidth, probe.WidthOf) : headline;
    }

    // A link that comes or goes changes the detail's width at the next layout, which may be later than the status's own check while an
    // animation holds the layout back: whether it wraps is judged again by the width it got, or its end stayed cut on one line.
    private void Detail_OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged)
        {
            UpdateToolTip();
        }
    }

    private void Link_OnClick(object sender, RoutedEventArgs e) => RaiseEvent(new StatusLinkEventArgs(LinkClickedEvent, this, second: false));

    private void SecondLink_OnClick(object sender, RoutedEventArgs e) => RaiseEvent(new StatusLinkEventArgs(LinkClickedEvent, this, second: true));

    // The text stops short of what is laid over the panel's end: the page's EndSpace, or the status's link.
    private void ApplyEndSpace()
    {
        var space = Math.Max(EndSpace, LinkSpace());
        foreach (var text in new[] { _headline, _detail })
        {
            if (text is null)
            {
                continue;
            }

            text.ClearValue(MarginProperty);
            if (space > 0)
            {
                var margin = text.Margin;
                text.Margin = new Thickness(margin.Left, margin.Top, Math.Max(margin.Right, space), margin.Bottom);
            }
        }

        UpdateToolTip();
    }

    // The link's width, a plain button's: its text (its actual width once laid out, else measured as the detail's text,
    // with a little to spare for the button's larger type) inside the button's padding and edge, at least the button's
    // width; with its room; 0 without a link.
    private double LinkSpace()
    {
        if (Status is not { Link.Length: > 0 } status || _detail is null)
        {
            return 0;
        }

        return Width(_link, status.Link) + (status.SecondLink.Length > 0 ? Width(_secondLink, status.SecondLink) + LinkGap : 0) + LinkRoom;

        double Width(ButtonBase? button, string text)
        {
            var shown = button is { ActualWidth: > 0 } link ? link.ActualWidth : 0;
            var measured = TextProbe.Like(_detail!).WidthOf(text) * 1.1 + LinkPadding;
            return Math.Max(LinkMinWidth, Math.Max(shown, measured));
        }
    }

    private void OnStatusChanged()
    {
        SetValue(KindKey, Status?.Kind ?? StatusKind.Idle);
        var percent = Status?.Percent;
        var known = percent is double value && !double.IsNaN(value);
        SetValue(ShowsProgressKey, percent is not null);
        SetValue(IsIndeterminateKey, percent is not null && !known);
        SetValue(ProgressKey, known ? Math.Clamp(percent!.Value, 0, 100) : 0.0);
        SetValue(PercentTextKey, known ? Math.Floor(Math.Clamp(percent!.Value, 0, 100)).ToString("0", CultureInfo.InvariantCulture) + "%" : "");
        var overall = Status?.OverallPercent;
        SetValue(ShowsOverallKey, overall is double share && !double.IsNaN(share) && Status!.Overall.Length > 0);
        SetValue(OverallProgressKey, overall is double whole && !double.IsNaN(whole) ? Math.Clamp(whole, 0, 100) : 0.0);
        FitHeadline();
        var link = Status?.Link ?? "";
        SetValue(HasLinkKey, link.Length > 0);
        SetValue(HasSecondLinkKey, link.Length > 0 && Status!.SecondLink.Length > 0);
        link += "\n" + Status?.SecondLink;
        if (link != _linkShown)
        {
            _linkShown = link;
            ApplyEndSpace();
        }
        // After the bindings have moved the new text into the template.
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () =>
        {
            UpdateToolTip();
            if (AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
            {
                UIElementAutomationPeer.CreatePeerForElement(this)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
            }
        });
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new StatusPanelAutomationPeer(this);

    // A detail too long for one line wraps to two; the whole text is the tooltip when the panel still cut a line short.
    private void UpdateToolTip()
    {
        if (_headline is null || _detail is null || Status is not { } status)
        {
            SetValue(DetailWrapsKey, false);
            SetValue(HasThirdLineKey, false);
            ToolTip = null;
            return;
        }

        var lineWidth = _detail.ActualWidth;
        var wraps = lineWidth > 0 && NaturalWidth(_detail) > lineWidth + 0.5;
        SetValue(DetailWrapsKey, wraps);
        var third = wraps && (status.Opl is not null || status.Back is not null || BaySearch.SaysOnButSilent(status.Detail)) && TextProbe.Like(_detail).LinesOf(_detail.Text, lineWidth) > 2;
        SetValue(HasThirdLineKey, third);
        var shortened = !string.Equals(_headline.Text, status.Headline, StringComparison.Ordinal);
        ToolTip = shortened || IsTrimmed(_headline) || (wraps && NaturalWidth(_detail) > (third ? 3 : 2) * lineWidth - 40) ? status.LogLine : null;
    }

    private static bool IsTrimmed(TextBlock text) => text.ActualWidth > 0 && NaturalWidth(text) > text.ActualWidth + 0.5;

    // The text's width on one line.
    private static double NaturalWidth(TextBlock text) => text.Text.Length == 0 ? 0 : TextProbe.Like(text).WidthOf(text.Text);

    // The template's text is hidden from UI Automation (WPF leaves templated TextBlocks out of the control view),
    // so the panel itself carries it: the headline as its name, the detail as its help text. It is the live region.
    private sealed class StatusPanelAutomationPeer(StatusPanel owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override string GetClassNameCore() => nameof(StatusPanel);

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.StatusBar;

        protected override string GetNameCore() => owner.Status?.Headline ?? "";

        protected override string GetHelpTextCore() => owner.Status is { Overall.Length: > 0 } status ? status.Detail + " " + status.Overall : owner.Status?.Detail ?? "";

        protected override AutomationLiveSetting GetLiveSettingCore() => AutomationLiveSetting.Polite;
    }
}

/// <summary>A click on a status's link, or on its second one.</summary>
public sealed class StatusLinkEventArgs(RoutedEvent routed, object source, bool second) : RoutedEventArgs(routed, source)
{
    public bool Second { get; } = second;
}
