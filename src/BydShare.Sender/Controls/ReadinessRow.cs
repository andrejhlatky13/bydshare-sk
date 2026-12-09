using Microsoft.Maui.Controls.Shapes;

namespace BydShare.Sender.Controls;

/// <summary>One line of the readiness checklist: icon, title, state text, and a fix button when something is missing.</summary>
public sealed class ReadinessRow : Grid
{
    private readonly IconView _stateIcon = new() { WidthRequest = 18, HeightRequest = 18, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
    private readonly Border _badge = new()
    {
        WidthRequest = 32, HeightRequest = 32, StrokeThickness = 0, VerticalOptions = LayoutOptions.Center,
        StrokeShape = new RoundRectangle { CornerRadius = 16 },
    };
    private readonly Label _title = new() { FontFamily = "PlexSemi", FontSize = 15, LineBreakMode = LineBreakMode.WordWrap };
    private readonly Label _detail = new() { FontSize = 12, LineBreakMode = LineBreakMode.WordWrap };
    private readonly Button _fix = new()
    {
        Text = "Opraviť", HeightRequest = 44, CornerRadius = 12, FontSize = 13, Padding = new Thickness(14, 0),
        VerticalOptions = LayoutOptions.Center, FontFamily = "PlexSemi",
    };

    public event EventHandler? FixClicked;

    public ReadinessRow(string glyph, string title)
    {
        ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)];
        ColumnSpacing = 12;
        Padding = new Thickness(0, 6);
        MinimumHeightRequest = 56;

        var icon = new IconView { Glyph = glyph, WidthRequest = 22, HeightRequest = 22, VerticalOptions = LayoutOptions.Center };
        icon.SetDynamicResource(IconView.TintProperty, "TextMuted");
        _title.Text = title;
        _title.SetDynamicResource(Label.TextColorProperty, "TextMain");
        _detail.SetDynamicResource(Label.TextColorProperty, "TextMuted");
        _fix.SetDynamicResource(VisualElement.BackgroundColorProperty, "AccentSoft");
        _fix.SetDynamicResource(Button.TextColorProperty, "TextMain");
        _fix.Clicked += (_, e) => FixClicked?.Invoke(this, e);

        var text = new VerticalStackLayout { Spacing = 1, VerticalOptions = LayoutOptions.Center, Children = { _title, _detail } };
        _badge.Content = _stateIcon;
        var trailing = new HorizontalStackLayout { Spacing = 10, VerticalOptions = LayoutOptions.Center, Children = { _badge, _fix } };

        Children.Add(icon); SetColumn((BindableObject)icon, 0);
        Children.Add(text); SetColumn((BindableObject)text, 1);
        Children.Add(trailing); SetColumn((BindableObject)trailing, 2);
    }

    /// <summary>For things the app cannot verify (e.g. vendor "autostart"): neutral badge, a hint and an action button.</summary>
    public void SetNeutral(string detail, string buttonText)
    {
        _detail.Text = detail;
        ShowBadge("alert", "Surface2", "TextMuted");
        _fix.Text = buttonText;
        _fix.IsVisible = true;
    }

    /// <summary>Green check in a circle when OK; amber warning in a circle plus a fix button when not.</summary>
    public void SetState(bool ok, string okText, string fixText)
    {
        _detail.Text = ok ? okText : fixText;
        if (ok) ShowBadge("check", "SuccessSoft", "Success");
        else ShowBadge("alert", "WarningSoft", "Warning");
        _fix.IsVisible = !ok;
    }

    private void ShowBadge(string glyph, string backgroundKey, string tintKey)
    {
        _stateIcon.Glyph = glyph;
        _stateIcon.SetDynamicResource(IconView.TintProperty, tintKey);
        _badge.SetDynamicResource(VisualElement.BackgroundColorProperty, backgroundKey);
    }
}
