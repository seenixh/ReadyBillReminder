using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Threading;
using BillReminder.Core;

namespace BillReminder.App.Views;

/// <summary>
/// A small always-on-top card in the corner of the screen listing the bills that need attention.
/// It stays until the user closes it, so a reminder can't silently disappear the way a notification can.
/// </summary>
public partial class ReminderPopup : Window, Celebrations.ICelebrationHost
{
    FrameworkElement Celebrations.ICelebrationHost.CelebrationArea => Card;

    double Celebrations.ICelebrationHost.CelebrationCornerRadius => Card.CornerRadius.TopLeft;

    private readonly BillService _service;
    private readonly bool _isTest;

    internal ReminderPopup(BillService service, bool isTest = false)
    {
        _service = service;
        _isTest = isTest;
        InitializeComponent();
        DataContext = this;
        Refresh();
        SizeChanged += (_, _) => PlaceInCorner();
        Loaded += (_, _) => PlaceInCorner();
    }

    public ObservableCollection<BillRowVm> Items { get; } = [];

    public bool CanPay => !_isTest;

    public void Refresh()
    {
        var now = _service.Now;
        var today = DateOnly.FromDateTime(now);
        Items.Clear();

        if (_isTest)
        {
            var sample = new Bill { Name = "Sample bill", Amount = 42.50m, DueDate = today.AddDays(2) };
            Items.Add(BillRowVm.Create(sample, _service.Settings, now));
            TitleText.Text = "Test reminder";
            SubtitleText.Text = "This is what a reminder looks like.";
            return;
        }

        foreach (var bill in _service.DueNowBills().Where(b => BillSchedule.IsAlerting(b, _service.Settings, now)))
            Items.Add(BillRowVm.Create(bill, _service.Settings, now));

        int overdue = Items.Count(i => i.Bill.DueDate < today);
        TitleText.Text = Items.Count == 1 ? "A bill needs your attention" : $"{Items.Count} bills need your attention";
        SubtitleText.Text = overdue > 0 ? (overdue == 1 ? "1 is overdue" : $"{overdue} are overdue") : BillText.LongDate(today);

        if (Items.Count == 0)
        {
            // Close once nothing is left (but not while a "mark paid" dialog from here is still open).
            Dispatcher.BeginInvoke(() =>
            {
                if (Items.Count == 0 && !BillActions.IsDialogOpen && IsLoaded) Close();
            }, DispatcherPriority.Background);
        }
    }

    private void PlaceInCorner()
    {
        var area = SystemParameters.WorkArea;
        Left = area.Right - ActualWidth;
        Top = area.Bottom - ActualHeight;
    }

    private void Paid_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is BillRowVm row) BillActions.MarkPaid(this, row.Bill);
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        App.Instance.ShowMainWindow();
        Close();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
