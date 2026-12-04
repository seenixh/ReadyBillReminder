using BillReminder.Core;
using static BillReminder.Core.Tests.Make;

namespace BillReminder.Core.Tests;

public class ReminderTests
{
    // Electric bill due Fri Dec 4 2026, remind 3 days before at the default 9:00 AM => Tue Dec 1, 9:00 AM.
    private static (BillService Service, FakeClock Clock, MemoryStore Store, Bill Bill) Setup(
        DateTime now, AppSettings? settings = null, int remindDays = 3, TimeOnly? remindTime = null,
        RecurrenceKind kind = RecurrenceKind.Monthly)
    {
        var (service, clock, store) = Service(now, settings);
        var bill = service.AddBill(Input("Electric", D(2026, 12, 4), kind, remindDays, remindTime, 120m));
        return (service, clock, store, bill);
    }

    [Fact]
    public void Reminder_instant_is_days_before_at_the_default_time()
    {
        var (service, _, _, bill) = Setup(T(2026, 11, 28, 12));
        Assert.Equal(T(2026, 12, 1, 9), BillSchedule.ReminderInstant(bill, service.Settings));
    }

    [Fact]
    public void Bill_specific_time_overrides_the_default()
    {
        var (service, _, _, bill) = Setup(T(2026, 11, 28, 12), remindTime: new TimeOnly(18, 30));
        Assert.Equal(T(2026, 12, 1, 18, 30), BillSchedule.ReminderInstant(bill, service.Settings));
    }

    [Fact]
    public void Status_moves_from_upcoming_to_reminding_exactly_at_the_reminder_moment()
    {
        var (service, clock, _, bill) = Setup(T(2026, 12, 1, 8, 59, 59));
        Assert.Equal(BillStatus.Upcoming, service.StatusOf(bill));
        Assert.Empty(service.CheckReminders());

        clock.Now = T(2026, 12, 1, 9, 0, 0);
        Assert.Equal(BillStatus.Reminding, service.StatusOf(bill));
        var notices = service.CheckReminders();
        Assert.Single(notices);
        Assert.True(notices[0].IsFirstNotice);
    }

    [Fact]
    public void Status_is_due_today_then_overdue()
    {
        var (service, clock, _, bill) = Setup(T(2026, 12, 4, 0, 0, 1));
        Assert.Equal(BillStatus.DueToday, service.StatusOf(bill));
        clock.Now = T(2026, 12, 5, 0, 0, 1);
        Assert.Equal(BillStatus.Overdue, service.StatusOf(bill));
    }

    [Fact]
    public void First_notice_fires_once_not_on_every_check()
    {
        var (service, clock, _, _) = Setup(T(2026, 12, 1, 9, 0, 5));
        Assert.Single(service.CheckReminders());
        clock.Now = T(2026, 12, 1, 9, 0, 20);
        Assert.Empty(service.CheckReminders());
        clock.Now = T(2026, 12, 1, 23, 59);
        Assert.Empty(service.CheckReminders());
    }

    [Fact]
    public void Missed_reminder_fires_immediately_when_the_app_starts_late()
    {
        // The PC was off on Dec 1; it is switched on at 7:15 AM on Dec 3 (before the usual 9:00 time).
        var (service, _, _, _) = Setup(T(2026, 12, 3, 7, 15));
        var notices = service.CheckReminders();
        Assert.Single(notices);
        Assert.True(notices[0].IsFirstNotice);
    }

    [Fact]
    public void Repeats_daily_at_the_reminder_time_until_paid()
    {
        var (service, clock, _, _) = Setup(T(2026, 12, 1, 9, 0));
        Assert.Single(service.CheckReminders());

        clock.Now = T(2026, 12, 2, 8, 59);
        Assert.Empty(service.CheckReminders()); // not before 9:00
        clock.Now = T(2026, 12, 2, 9, 0);
        var repeat = Assert.Single(service.CheckReminders());
        Assert.False(repeat.IsFirstNotice);
        clock.Now = T(2026, 12, 2, 15, 0);
        Assert.Empty(service.CheckReminders()); // once per day

        clock.Now = T(2026, 12, 6, 9, 0); // overdue: keeps reminding
        var overdue = Assert.Single(service.CheckReminders());
        Assert.Equal(BillStatus.Overdue, overdue.Status);
    }

    [Fact]
    public void Without_daily_repeat_reminds_at_start_and_again_on_the_due_date_only()
    {
        var settings = new AppSettings { RepeatDailyUntilPaid = false };
        var (service, clock, _, _) = Setup(T(2026, 12, 1, 9, 0), settings);
        Assert.Single(service.CheckReminders());

        clock.Now = T(2026, 12, 2, 9, 0);
        Assert.Empty(service.CheckReminders());
        clock.Now = T(2026, 12, 3, 9, 0);
        Assert.Empty(service.CheckReminders());
        clock.Now = T(2026, 12, 4, 9, 0);
        Assert.Single(service.CheckReminders()); // due day
        clock.Now = T(2026, 12, 5, 9, 0);
        Assert.Empty(service.CheckReminders());
    }

    [Fact]
    public void Zero_days_before_reminds_on_the_due_date_at_the_set_time()
    {
        var (service, clock, _, bill) = Setup(T(2026, 12, 4, 6, 0), remindDays: 0, remindTime: new TimeOnly(7, 30));
        Assert.Equal(BillStatus.DueToday, service.StatusOf(bill)); // listed as due today
        Assert.Empty(service.CheckReminders());                     // but not announced before 7:30
        clock.Now = T(2026, 12, 4, 7, 30);
        Assert.Single(service.CheckReminders());
    }

    [Fact]
    public void Marking_paid_moves_to_next_due_date_and_resets_the_reminder()
    {
        var (service, clock, _, bill) = Setup(T(2026, 12, 2, 10, 0));
        Assert.Single(service.CheckReminders());

        service.MarkPaid(bill.Id, D(2026, 12, 2), 118.40m);
        Assert.Equal(D(2027, 1, 4), bill.DueDate);
        Assert.Equal(BillStatus.Upcoming, service.StatusOf(bill));
        Assert.Empty(service.CheckReminders());
        Assert.Equal(118.40m, bill.Payments.Single().AmountPaid);
        Assert.Equal(D(2026, 12, 4), bill.Payments.Single().DueDate);

        clock.Now = T(2027, 1, 1, 9, 0); // next reminder: Jan 4 - 3 days
        var notice = Assert.Single(service.CheckReminders());
        Assert.True(notice.IsFirstNotice);
    }

    [Fact]
    public void Paying_a_one_time_bill_completes_it_and_stops_reminders()
    {
        var (service, clock, _, bill) = Setup(T(2026, 12, 6, 10, 0), kind: RecurrenceKind.OneTime);
        Assert.Single(service.CheckReminders());
        service.MarkPaid(bill.Id, D(2026, 12, 6), null);

        Assert.True(bill.IsCompleted);
        Assert.Equal(BillStatus.Paid, service.StatusOf(bill));
        clock.Now = T(2026, 12, 7, 9, 0);
        Assert.Empty(service.CheckReminders());
        Assert.Throws<InvalidOperationException>(() => service.MarkPaid(bill.Id, D(2026, 12, 7), null));
    }

    [Fact]
    public void Undo_last_payment_restores_the_due_date_without_re_announcing()
    {
        var (service, _, _, bill) = Setup(T(2026, 12, 2, 10, 0));
        Assert.Single(service.CheckReminders());
        service.MarkPaid(bill.Id, D(2026, 12, 2), 120m);

        Assert.True(service.UndoLastPayment(bill.Id));
        Assert.Equal(D(2026, 12, 4), bill.DueDate);
        Assert.Empty(bill.Payments);
        Assert.Equal(BillStatus.Reminding, service.StatusOf(bill));
        Assert.Empty(service.CheckReminders()); // the user already saw today's reminder
    }

    [Fact]
    public void Changing_the_reminder_settings_re_arms_the_reminder()
    {
        var (service, clock, _, bill) = Setup(T(2026, 12, 1, 9, 0));
        Assert.Single(service.CheckReminders());

        // Move the reminder later (1 day before). It should fire again when that moment arrives.
        var input = BillInput.From(bill);
        input.RemindDaysBefore = 1;
        service.UpdateBill(bill.Id, input);
        Assert.Equal(BillStatus.Upcoming, service.StatusOf(bill));
        Assert.Empty(service.CheckReminders());

        clock.Now = T(2026, 12, 3, 9, 0);
        Assert.True(Assert.Single(service.CheckReminders()).IsFirstNotice);
    }

    [Fact]
    public void Renaming_a_bill_does_not_re_announce_or_re_anchor()
    {
        var (service, clock, _) = Service(T(2026, 1, 29, 12, 0));
        var bill = service.AddBill(Input("Rent", D(2026, 1, 31), RecurrenceKind.Monthly));
        Assert.Single(service.CheckReminders());
        service.MarkPaid(bill.Id, D(2026, 1, 30), null);
        Assert.Equal(D(2026, 2, 28), bill.DueDate);

        clock.Now = T(2026, 2, 26, 9, 0);
        Assert.Single(service.CheckReminders());
        var input = BillInput.From(bill);
        input.Name = "Apartment rent";
        service.UpdateBill(bill.Id, input);
        Assert.Empty(service.CheckReminders());

        service.MarkPaid(bill.Id, D(2026, 2, 27), null);
        Assert.Equal(D(2026, 3, 31), bill.DueDate); // still anchored to the 31st
    }

    [Fact]
    public void Glow_starts_with_the_reminder_and_dismiss_lasts_until_the_next_notice()
    {
        var (service, clock, _, bill) = Setup(T(2026, 12, 1, 8, 0));
        Assert.Equal(GlowLevel.None, service.GlowLevel);

        clock.Now = T(2026, 12, 1, 9, 0);
        service.CheckReminders();
        Assert.Equal(GlowLevel.Due, service.GlowLevel);

        Assert.Equal(1, service.DismissGlow());
        Assert.Equal(GlowLevel.None, service.GlowLevel);
        clock.Now = T(2026, 12, 1, 20, 0);
        service.CheckReminders();
        Assert.Equal(GlowLevel.None, service.GlowLevel); // still dismissed today

        clock.Now = T(2026, 12, 2, 9, 0);
        service.CheckReminders(); // next daily notice
        Assert.Equal(GlowLevel.Due, service.GlowLevel);

        clock.Now = T(2026, 12, 5, 9, 0);
        service.CheckReminders();
        Assert.Equal(GlowLevel.Overdue, service.GlowLevel);

        service.MarkPaid(bill.Id, D(2026, 12, 5), null);
        Assert.Equal(GlowLevel.None, service.GlowLevel);
    }

    [Fact]
    public void Dismissing_glow_only_affects_bills_glowing_now()
    {
        var (service, clock, _) = Service(T(2026, 12, 1, 9, 0));
        var electric = service.AddBill(Input("Electric", D(2026, 12, 4)));
        var water = service.AddBill(Input("Water", D(2026, 12, 20)));
        service.CheckReminders();
        Assert.Equal(1, service.DismissGlow());

        clock.Now = T(2026, 12, 17, 9, 0); // water's reminder starts
        service.CheckReminders();
        Assert.Contains(water, service.GlowingBills());
        Assert.Contains(electric, service.GlowingBills()); // electric re-glows with its daily notice
    }

    [Fact]
    public void Due_now_list_is_sorted_overdue_first_and_excludes_paid_and_future()
    {
        var (service, _, _) = Service(T(2026, 12, 10, 12, 0));
        service.AddBill(Input("Later", D(2026, 12, 30)));
        service.AddBill(Input("Soon", D(2026, 12, 12)));
        service.AddBill(Input("Late", D(2026, 12, 5)));
        var paid = service.AddBill(Input("Done", D(2026, 12, 9), RecurrenceKind.OneTime));
        service.MarkPaid(paid.Id, D(2026, 12, 9), null);

        Assert.Equal(["Late", "Soon"], service.DueNowBills().Select(b => b.Name));
    }

    [Fact]
    public void Every_change_is_saved()
    {
        var (service, _, store) = Service(T(2026, 12, 1, 9, 0));
        var bill = service.AddBill(Input("Phone", D(2026, 12, 15)));
        service.MarkPaid(bill.Id, D(2026, 12, 1), 60m);
        service.UndoLastPayment(bill.Id);
        service.DeleteBill(bill.Id);
        Assert.Equal(4, store.SaveCount);
    }

    [Fact]
    public void Calendar_shows_paid_current_and_projected_dates()
    {
        var (service, clock, _) = Service(T(2026, 11, 3, 12, 0));
        var phone = service.AddBill(Input("Phone", D(2026, 11, 5), RecurrenceKind.Weekly));
        service.MarkPaid(phone.Id, D(2026, 11, 3), 20m);   // pays Nov 5; next Nov 12
        clock.Now = T(2026, 11, 14, 12, 0);                  // Nov 12 is now overdue

        var entries = service.CalendarEntries(D(2026, 11, 1), D(2026, 11, 30));
        Assert.Equal(
            [(D(2026, 11, 5), CalendarEntryKind.Paid), (D(2026, 11, 12), CalendarEntryKind.Current),
             (D(2026, 11, 19), CalendarEntryKind.Projected), (D(2026, 11, 26), CalendarEntryKind.Projected)],
            entries.Select(e => (e.Date, e.Kind)));
        Assert.Equal(BillStatus.Overdue, entries[1].Status);

        // A month in the future only has projected dates.
        var march = service.CalendarEntries(D(2027, 3, 1), D(2027, 3, 31));
        Assert.All(march, e => Assert.Equal(CalendarEntryKind.Projected, e.Kind));
        Assert.Equal(4, march.Count);
    }

    [Fact]
    public void Hidden_bill_gets_no_reminders_or_glow_and_leaves_due_now_and_calendar()
    {
        var (service, clock, _, bill) = Setup(T(2026, 12, 1, 9, 0));
        Assert.Single(service.CheckReminders());
        Assert.Equal(GlowLevel.Due, service.GlowLevel);

        service.HideBill(bill.Id);
        Assert.True(bill.IsHidden);
        Assert.Equal(D(2026, 12, 1), bill.HiddenOn);
        Assert.Equal(BillStatus.Hidden, service.StatusOf(bill));
        Assert.Equal(GlowLevel.None, service.GlowLevel);
        Assert.Empty(service.DueNowBills());
        Assert.Empty(service.CalendarEntries(D(2026, 11, 1), D(2027, 3, 31)));

        clock.Now = T(2026, 12, 9, 9, 0); // days later, overdue, still silent
        Assert.Empty(service.CheckReminders());
    }

    [Fact]
    public void Unhide_right_away_restores_the_bill_exactly()
    {
        var (service, _, _, bill) = Setup(T(2026, 12, 1, 9, 0));
        Assert.Single(service.CheckReminders());
        service.HideBill(bill.Id);
        service.UnhideBill(bill.Id, skipMissedDueDates: false);

        Assert.False(bill.IsHidden);
        Assert.Null(bill.HiddenOn);
        Assert.Equal(D(2026, 12, 4), bill.DueDate);
        Assert.Empty(service.CheckReminders()); // already announced before hiding
        Assert.Equal(GlowLevel.Due, service.GlowLevel);
    }

    [Fact]
    public void Unhide_after_missed_due_dates_can_skip_to_the_next_due_date()
    {
        var (service, clock, _, bill) = Setup(T(2026, 11, 20, 12, 0)); // monthly, due Dec 4
        service.HideBill(bill.Id);

        clock.Now = T(2027, 2, 10, 12, 0); // Dec 4, Jan 4 and Feb 4 passed while hidden
        Assert.True(service.MissedDueDateWhileHidden(bill));
        Assert.Equal(D(2027, 3, 4), service.NextDueDateFromToday(bill));

        service.UnhideBill(bill.Id, skipMissedDueDates: true);
        Assert.Equal(D(2027, 3, 4), bill.DueDate);
        Assert.Empty(bill.Payments); // skipped, not marked paid
        Assert.Equal(BillStatus.Upcoming, service.StatusOf(bill));
    }

    [Fact]
    public void Unhide_without_skipping_keeps_the_overdue_date()
    {
        var (service, clock, _, bill) = Setup(T(2026, 11, 20, 12, 0));
        service.HideBill(bill.Id);
        clock.Now = T(2026, 12, 10, 12, 0);

        service.UnhideBill(bill.Id, skipMissedDueDates: false);
        Assert.Equal(D(2026, 12, 4), bill.DueDate);
        Assert.Equal(BillStatus.Overdue, service.StatusOf(bill));
        Assert.Single(service.CheckReminders());
    }

    [Fact]
    public void Validation_rejects_bad_input()
    {
        var input = Input(" ", D(2026, 12, 1));
        input.Amount = -5;
        input.RemindDaysBefore = 400;
        var errors = input.Validate();
        Assert.Equal(3, errors.Count);

        var (service, _, _) = Service(T(2026, 12, 1));
        Assert.Throws<ArgumentException>(() => service.AddBill(input));
        Assert.Empty(service.Bills);
    }

    [Fact]
    public void Coming_up_lists_each_bill_due_in_the_next_30_days_that_isnt_due_yet()
    {
        var (service, _, _) = Service(T(2026, 12, 1, 9));
        service.AddBill(Input("Rent", D(2026, 12, 1)));                                 // due now: in the main list instead
        service.AddBill(Input("Phone", D(2026, 12, 3)));                                // its reminder has started
        service.AddBill(Input("Water", D(2026, 12, 10)));
        service.AddBill(Input("Alpha", D(2026, 12, 10)));
        service.AddBill(Input("Lunch club", D(2026, 12, 8), RecurrenceKind.Weekly));    // listed once, by its next date
        service.AddBill(Input("Gym", D(2026, 12, 31)));                                 // exactly 30 days away
        service.AddBill(Input("Insurance", D(2027, 1, 1)));                             // 31 days away
        var gift = service.AddBill(Input("Gift", D(2026, 12, 5), RecurrenceKind.OneTime));
        service.MarkPaid(gift.Id, D(2026, 12, 1), null);
        var old = service.AddBill(Input("Old plan", D(2026, 12, 15)));
        service.HideBill(old.Id);

        Assert.Equal(["Lunch club", "Alpha", "Water", "Gym"], service.ComingUpBills().Select(b => b.Name));
        Assert.Equal(["Lunch club"], service.ComingUpBills(days: 7).Select(b => b.Name));
        Assert.Equal(30, BillService.ComingUpDays);
    }

    [Theory]
    [InlineData(2, 0, 2)]       // no movement
    [InlineData(2, 8, 2)]       // less than half a row
    [InlineData(2, 10, 3)]      // more than half a row down: one more bill
    [InlineData(2, 9, 3)]       // exactly half a row
    [InlineData(2, -10, 1)]     // up: one fewer
    [InlineData(2, -30, 0)]     // up past the last row: hidden
    [InlineData(2, -500, 0)]
    [InlineData(2, 500, 7)]     // never more rows than bills
    [InlineData(0, 10, 1)]      // dragging a hidden list open again
    [InlineData(9, 0, 7)]       // a saved size bigger than the list
    public void Dragging_the_next_list_bar_changes_it_by_whole_rows(int startRows, double pixelsMoved, int expected)
    {
        Assert.Equal(expected, WidgetNextList.RowsAfterDrag(startRows, pixelsMoved, pixelsPerRow: 18, mostRows: 7));
    }

    [Fact]
    public void Dragging_the_next_list_bar_ignores_nonsense()
    {
        Assert.Equal(2, WidgetNextList.RowsAfterDrag(2, double.NaN, 18, 7));
        Assert.Equal(2, WidgetNextList.RowsAfterDrag(2, 50, 0, 7));
        Assert.Equal(0, WidgetNextList.RowsAfterDrag(2, 50, 18, 0));
    }

    [Fact]
    public void The_next_30_days_list_shows_two_bills_by_default_and_can_be_hidden()
    {
        Assert.Equal(2, new AppSettings().WidgetNextRows);

        var hidden = new AppData { Settings = new AppSettings { WidgetNextRows = 0 } };
        hidden.Normalize();
        Assert.Equal(0, hidden.Settings.WidgetNextRows);

        var odd = new AppData { Settings = new AppSettings { WidgetNextRows = -3 } };
        odd.Normalize();
        Assert.Equal(0, odd.Settings.WidgetNextRows);
    }

    [Fact]
    public void An_amount_due_is_used_instead_of_the_usual_amount_until_cleared()
    {
        var (service, _, store, bill) = Setup(T(2026, 12, 2, 10, 0));
        Assert.Null(bill.AmountDueNow);
        Assert.Equal(120m, bill.AmountToPay); // falls back to the usual amount

        int saves = store.SaveCount;
        Assert.True(service.SetAmountDue(bill.Id, 3456.345m));
        Assert.Equal(3456.35m, bill.AmountDueNow); // rounded to cents
        Assert.Equal(3456.35m, bill.AmountToPay);
        Assert.Equal(D(2026, 12, 4), bill.AmountDueFor);
        Assert.Equal(120m, bill.Amount); // the usual amount is left alone
        Assert.Equal(saves + 1, store.SaveCount);

        Assert.False(service.SetAmountDue(bill.Id, 3456.35m)); // no change, no save
        Assert.Equal(saves + 1, store.SaveCount);

        Assert.True(service.SetAmountDue(bill.Id, null));
        Assert.Null(bill.AmountDue);
        Assert.Null(bill.AmountDueFor);
        Assert.Equal(120m, bill.AmountToPay);
    }

    [Fact]
    public void An_amount_due_must_be_in_range_and_the_bill_not_done()
    {
        var (service, _, _, bill) = Setup(T(2026, 12, 2, 10, 0), kind: RecurrenceKind.OneTime);
        Assert.Throws<ArgumentException>(() => service.SetAmountDue(bill.Id, -1m));
        Assert.Throws<ArgumentException>(() => service.SetAmountDue(bill.Id, BillInput.MaxAmount + 1));
        Assert.Null(bill.AmountDue);

        Assert.True(service.SetAmountDue(bill.Id, 0m)); // zero is a real amount ("nothing owed this time")
        Assert.Equal(0m, bill.AmountToPay);

        service.MarkPaid(bill.Id, D(2026, 12, 2), 0m);
        Assert.Null(bill.AmountDueNow);
        Assert.Throws<InvalidOperationException>(() => service.SetAmountDue(bill.Id, 5m));
    }

    [Fact]
    public void Paying_ends_the_amount_due_and_undoing_brings_it_back()
    {
        var (service, _, _, bill) = Setup(T(2026, 12, 2, 10, 0));
        service.SetAmountDue(bill.Id, 98.76m);

        service.MarkPaid(bill.Id, D(2026, 12, 2), bill.AmountToPay);
        Assert.Equal(98.76m, bill.Payments.Single().AmountPaid);
        Assert.Equal(D(2027, 1, 4), bill.DueDate);
        Assert.Null(bill.AmountDueNow); // next month's bill starts without one
        Assert.Equal(120m, bill.AmountToPay);

        Assert.True(service.UndoLastPayment(bill.Id));
        Assert.Equal(98.76m, bill.AmountDueNow);

        // Moving the due date by editing the bill is a different occurrence, so the amount due no longer applies.
        var input = BillInput.From(bill);
        input.DueDate = D(2026, 12, 10);
        service.UpdateBill(bill.Id, input);
        Assert.Null(bill.AmountDueNow);
        Assert.Equal(120m, bill.AmountToPay);
    }

    [Fact]
    public void An_amount_due_survives_saving_and_odd_values_are_repaired()
    {
        var (service, _, _, bill) = Setup(T(2026, 12, 2, 10, 0));
        service.SetAmountDue(bill.Id, 45.5m);

        var json = System.Text.Json.JsonSerializer.Serialize(service.Data, JsonDataStore.JsonOptions);
        var loaded = System.Text.Json.JsonSerializer.Deserialize<AppData>(json, JsonDataStore.JsonOptions)!;
        loaded.Normalize();
        var copy = loaded.Bills.Single();
        Assert.Equal(45.5m, copy.AmountDue);
        Assert.Equal(D(2026, 12, 4), copy.AmountDueFor);
        Assert.Equal(45.5m, copy.AmountToPay);
        Assert.DoesNotContain("AmountToPay", json);

        var odd = new AppData
        {
            Bills =
            [
                new Bill { Name = "Negative", DueDate = D(2026, 12, 4), AmountDue = -5m, AmountDueFor = D(2026, 12, 4) },
                new Bill { Name = "Too big", DueDate = D(2026, 12, 4), AmountDue = BillInput.MaxAmount + 1, AmountDueFor = D(2026, 12, 4) },
                new Bill { Name = "No date", DueDate = D(2026, 12, 4), AmountDue = 10m },
                new Bill { Name = "No amount", DueDate = D(2026, 12, 4), AmountDueFor = D(2026, 12, 4) },
            ],
        };
        odd.Normalize();
        Assert.All(odd.Bills, b =>
        {
            Assert.Null(b.AmountDue);
            Assert.Null(b.AmountDueFor);
        });
    }
}
