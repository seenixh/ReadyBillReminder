using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using BillReminder.Core;

namespace BillReminder.App.Controls;

/// <summary>Shows a date like "Fri, Dec 5, 2026"; clicking it pops up a large calendar.</summary>
public partial class DateField : UserControl
{
    private DateOnly _date = DateOnly.FromDateTime(DateTime.Today);
    private bool _suppressSelection;
    private DateTime _closedAtUtc;

    public DateField()
    {
        InitializeComponent();
        UpdateText();
    }

    public event EventHandler? DateChanged;

    public string AutomationName
    {
        get => System.Windows.Automation.AutomationProperties.GetName(OpenButton);
        set => System.Windows.Automation.AutomationProperties.SetName(OpenButton, value);
    }

    public DateOnly Date
    {
        get => _date;
        set
        {
            if (_date == value) return;
            _date = value;
            UpdateText();
            DateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void UpdateText() => DateText.Text = BillText.LongDate(_date);

    private void OpenButton_Click(object sender, RoutedEventArgs e)
    {
        // A click on the button while the calendar is open first closes it (it isn't "sticky");
        // don't immediately reopen it.
        if ((DateTime.UtcNow - _closedAtUtc).TotalMilliseconds < 250) return;

        _suppressSelection = true;
        var selected = _date.ToDateTime(TimeOnly.MinValue);
        Picker.SelectedDate = selected;
        Picker.DisplayDate = selected;
        _suppressSelection = false;

        CalendarPopup.IsOpen = true;
        Dispatcher.BeginInvoke(() => Picker.Focus());
    }

    private void Picker_SelectedDatesChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelection || Picker.SelectedDate is not DateTime picked) return;
        Date = DateOnly.FromDateTime(picked);
    }

    private void Picker_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        // WPF's Calendar keeps the mouse captured after a click; release it so the next click works normally.
        if (Mouse.Captured is CalendarItem or CalendarDayButton) Mouse.Capture(null);

        // Close only when a day was clicked (not the month arrows or header).
        if (FindAncestor<CalendarDayButton>(e.OriginalSource as DependencyObject) is not null)
            Dispatcher.BeginInvoke(Close);
    }

    private void Picker_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Enter or Key.Escape)
        {
            e.Handled = true;
            Close();
        }
    }

    private void Today_Click(object sender, RoutedEventArgs e)
    {
        Date = DateOnly.FromDateTime(DateTime.Today);
        Close();
    }

    private void CalendarPopup_Closed(object? sender, EventArgs e) => _closedAtUtc = DateTime.UtcNow;

    private void Close()
    {
        CalendarPopup.IsOpen = false;
        OpenButton.Focus();
    }

    private static T? FindAncestor<T>(DependencyObject? node) where T : DependencyObject
    {
        while (node is not null)
        {
            if (node is T match) return match;
            node = node is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node);
        }
        return null;
    }
}
