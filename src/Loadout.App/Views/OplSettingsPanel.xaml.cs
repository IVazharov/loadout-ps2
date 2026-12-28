using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Loadout.App;

/// <summary>
/// The panel of PS2 Setup's tab "OPL's settings" (<see cref="OplTabViewModel"/>). What stays here is what a binding can't
/// do: the password, which a PasswordBox doesn't bind, and the typing rules of the boxes (digits only for the port;
/// letters, digits and "-" for a NetBIOS name; printable ASCII for the share, the user and the password, as these values
/// must be exact), which refuse any other character as it is typed or pasted.
/// </summary>
public partial class OplSettingsPanel : UserControl
{
    private OplTabViewModel? _model;

    // True while the box is given the form's password, which isn't then an edit.
    private bool _showingPassword;

    public OplSettingsPanel()
    {
        InitializeComponent();
    }

    private static bool IsPrintable(char c) => c is >= ' ' and <= '~';

    private static bool IsNameChar(char c) => char.IsAsciiLetterOrDigit(c) || c == '-';

    // Refuses typed text with a character the box doesn't take.
    private static void Refuse(TextCompositionEventArgs e, Func<char, bool> allowed)
    {
        if (!e.Text.All(allowed))
        {
            e.Handled = true;
        }
    }

    // A paste keeps only the characters the box takes; into the PasswordBox, which can't be given part of it, a paste
    // with any other character is refused.
    private static void Filter(object sender, DataObjectPastingEventArgs e, Func<char, bool> allowed)
    {
        if (e.SourceDataObject.GetData(DataFormats.UnicodeText, true) is not string text || text.All(allowed))
        {
            return;
        }

        e.CancelCommand();
        if (sender is TextBox box && new string([.. text.Where(allowed)]) is { Length: > 0 } kept)
        {
            // Text put in by code isn't held to MaxLength, so the paste is cut to the room left.
            var room = box.MaxLength > 0 ? Math.Max(0, box.MaxLength - (box.Text.Length - box.SelectionLength)) : kept.Length;
            box.SelectedText = kept[..Math.Min(kept.Length, room)];
            box.CaretIndex = box.SelectionStart + box.SelectionLength;
        }
    }

    // Made again as its tab or page shows, the panel's boxes show the form's values: none is half empty any more.
    private void Panel_OnLoaded(object sender, RoutedEventArgs e)
    {
        Attach(DataContext as OplTabViewModel);
        _model?.PanelShown();
    }

    // Another tab or page: a box left half empty holds nothing up there, and the password goes back to hidden, so it never shows again by itself.
    private void Panel_OnUnloaded(object sender, RoutedEventArgs e)
    {
        _model?.PanelGone();
        Attach(null);
        HidePassword();
    }

    private void Panel_OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsLoaded)
        {
            Attach(DataContext as OplTabViewModel);
        }
    }

    // Follows the tab's password while the panel shows.
    private void Attach(OplTabViewModel? model)
    {
        if (_model is not null)
        {
            _model.PropertyChanged -= Model_OnPropertyChanged;
            _model.PasswordHides -= Model_OnPasswordHides;
        }

        _model = model;
        if (_model is not null)
        {
            _model.PropertyChanged += Model_OnPropertyChanged;
            _model.PasswordHides += Model_OnPasswordHides;
            ShowPassword();
        }
    }

    private void Model_OnPasswordHides(object? sender, EventArgs e) => HidePassword();

    // The eye off: the PasswordBox again, the shown box emptied, so the password is in no text box but the hidden one.
    private void HidePassword() => PasswordEye.IsChecked = false;

    // The eye: on, a text box takes the PasswordBox's place with the same text and rules; off, the PasswordBox again.
    // The focus stays in the box, its caret at the end.
    private void PasswordEye_OnChanged(object sender, RoutedEventArgs e)
    {
        var shown = PasswordEye.IsChecked == true;
        var focused = PasswordBox.IsKeyboardFocusWithin || PlainPasswordBox.IsKeyboardFocusWithin || PasswordEye.IsKeyboardFocused;
        var label = shown ? "Hide the password" : "Show the password";
        PasswordEye.ToolTip = label;
        System.Windows.Automation.AutomationProperties.SetName(PasswordEye, label);
        _showingPassword = true;
        try
        {
            PlainPasswordBox.Text = shown ? _model?.Password ?? PasswordBox.Password : string.Empty;
        }
        finally
        {
            _showingPassword = false;
        }

        PlainPasswordBox.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        PasswordBox.Visibility = shown ? Visibility.Collapsed : Visibility.Visible;
        if (!shown)
        {
            ShowPassword();
        }

        if (focused && IsLoaded)
        {
            if (shown)
            {
                PlainPasswordBox.Focus();
                PlainPasswordBox.CaretIndex = PlainPasswordBox.Text.Length;
            }
            else
            {
                PasswordBox.Focus();
            }
        }
    }

    private void PlainPassword_OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_showingPassword && _model is not null && PlainPasswordBox.Visibility == Visibility.Visible)
        {
            _model.Password = PlainPasswordBox.Text;
        }
    }

    private void Model_OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(OplTabViewModel.Password))
        {
            ShowPassword();
        }
    }

    // The form's password in the box, when it differs: after Undo changes or a new read; in the shown box too while the
    // eye is on.
    private void ShowPassword()
    {
        if (_model is null)
        {
            return;
        }

        _showingPassword = true;
        try
        {
            if (PasswordBox.Password != _model.Password)
            {
                PasswordBox.Password = _model.Password;
            }

            if (PlainPasswordBox.Visibility == Visibility.Visible && PlainPasswordBox.Text != _model.Password)
            {
                PlainPasswordBox.Text = _model.Password;
                PlainPasswordBox.CaretIndex = PlainPasswordBox.Text.Length;
            }
        }
        finally
        {
            _showingPassword = false;
        }
    }

    private void Password_OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (!_showingPassword && _model is not null)
        {
            _model.Password = PasswordBox.Password;
        }
    }

    private void Printable_OnPreviewTextInput(object sender, TextCompositionEventArgs e) => Refuse(e, IsPrintable);

    private void Printable_OnPasting(object sender, DataObjectPastingEventArgs e) => Filter(sender, e, IsPrintable);

    private void Name_OnPreviewTextInput(object sender, TextCompositionEventArgs e) => Refuse(e, IsNameChar);

    private void Name_OnPasting(object sender, DataObjectPastingEventArgs e) => Filter(sender, e, IsNameChar);

    private void Digits_OnPreviewTextInput(object sender, TextCompositionEventArgs e) => Refuse(e, char.IsAsciiDigit);

    private void Digits_OnPasting(object sender, DataObjectPastingEventArgs e) => Filter(sender, e, char.IsAsciiDigit);

    // A box that takes no space: TextBox takes Space before PreviewTextInput, so it is refused here.
    private void NoSpace_OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space)
        {
            e.Handled = true;
        }
    }

    // The port box shows the port the form holds once it is left: never empty or 0.
    private void Port_OnLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => _model?.EndPortEdit();
}
