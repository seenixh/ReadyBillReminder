using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace BillReminder.App.Controls;

/// <summary>A whole-number input with large − / + buttons.</summary>
public partial class NumberBox : UserControl
{
    private int _value;
    private bool _updatingText;

    public NumberBox()
    {
        InitializeComponent();
        SetText();
    }

    public event EventHandler? ValueChanged;

    public int Minimum { get; set; }
    public int Maximum { get; set; } = 999;

    public string AutomationName
    {
        get => System.Windows.Automation.AutomationProperties.GetName(Box);
        set => System.Windows.Automation.AutomationProperties.SetName(Box, value);
    }

    public int Value
    {
        get => _value;
        set
        {
            value = Math.Clamp(value, Minimum, Maximum);
            if (_value == value)
            {
                SetText();
                return;
            }
            _value = value;
            SetText();
            ValueChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void SetText()
    {
        var text = _value.ToString(CultureInfo.CurrentCulture);
        if (Box.Text == text) return;
        _updatingText = true;
        Box.Text = text;
        Box.CaretIndex = text.Length;
        _updatingText = false;
    }

    private void Down_Click(object sender, RoutedEventArgs e) => Value--;

    private void Up_Click(object sender, RoutedEventArgs e) => Value++;

    private void Box_PreviewTextInput(object sender, TextCompositionEventArgs e) =>
        e.Handled = !e.Text.All(char.IsAsciiDigit);

    private void Box_Pasting(object sender, DataObjectPastingEventArgs e)
    {
        if (e.DataObject.GetData(typeof(string)) is not string text || !text.Trim().All(char.IsAsciiDigit))
            e.CancelCommand();
    }

    private void Box_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_updatingText) return;
        if (int.TryParse(Box.Text, NumberStyles.None, CultureInfo.CurrentCulture, out var parsed)
            && parsed >= Minimum && parsed <= Maximum && parsed != _value)
        {
            _value = parsed;
            ValueChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void Box_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (int.TryParse(Box.Text, NumberStyles.None, CultureInfo.CurrentCulture, out var parsed)) Value = parsed;
        else SetText();
    }

    private void Box_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Up) { Value++; e.Handled = true; }
        else if (e.Key == Key.Down) { Value--; e.Handled = true; }
    }

    private void Box_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!Box.IsKeyboardFocusWithin) return;
        Value += e.Delta > 0 ? 1 : -1;
        e.Handled = true;
    }
}
