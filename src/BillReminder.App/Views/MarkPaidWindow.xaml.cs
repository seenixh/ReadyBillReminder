using System.Windows;
using BillReminder.Core;

namespace BillReminder.App.Views;

public partial class MarkPaidWindow : Window
{
    private readonly BillService _service;
    private readonly Bill _bill;

    internal MarkPaidWindow(BillService service, Bill bill)
    {
        _service = service;
        _bill = bill;
        InitializeComponent();

        var today = service.Today;
        NameText.Text = bill.Name;
        DueText.Text = $"Due {BillText.LongDate(bill.DueDate)} · {BillText.DueText(bill.DueDate, today).ToLowerInvariant()}" +
                       (bill.AmountToPay is null ? "" : " · " + BillText.Amount(bill.AmountToPay));
        AmountBox.Text = BillText.AmountForEditing(bill.AmountToPay); // the amount due entered for this date, if any
        PaidOnField.Date = today;

        var next = bill.Recurrence.NextAfter(bill.AnchorDate, bill.DueDate);
        if (next is { } nextDue)
        {
            var reminder = nextDue.AddDays(-bill.RemindDaysBefore);
            NextText.Text = $"The next due date will be {BillText.LongDate(nextDue)}, with a reminder on {BillText.ShortDate(reminder, today)}.";
        }
        else
        {
            NextText.Text = "This one-time bill will be marked as done. You can undo this from its menu.";
        }

        AmountBox.TextChanged += (_, _) => ErrorText.Visibility = Visibility.Collapsed;
        Loaded += (_, _) =>
        {
            AmountBox.Focus();
            AmountBox.SelectAll();
        };
    }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        if (!BillText.TryParseAmount(AmountBox.Text, out var amount))
        {
            ErrorText.Text = "Please enter the amount as a number, like 45.99 — or leave it blank.";
            ErrorText.Visibility = Visibility.Visible;
            AmountBox.Focus();
            return;
        }

        try
        {
            _service.MarkPaid(_bill.Id, PaidOnField.Date, amount);
        }
        catch (Exception ex) when (ex is ArgumentException or KeyNotFoundException or InvalidOperationException)
        {
            ErrorText.Text = ex.Message;
            ErrorText.Visibility = Visibility.Visible;
            return;
        }

        DialogResult = true;
    }
}
