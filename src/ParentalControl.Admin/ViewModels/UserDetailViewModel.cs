using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ParentalControl.Core.Data;
using ParentalControl.Core.Models;

namespace ParentalControl.Admin.ViewModels;

public partial class UserDetailViewModel : ObservableObject
{
    private readonly Dictionary<string, string> _sidToUsername;
    private readonly Action _navigateBack;

    public UserRow User { get; }

    /// <summary>Monday to Sunday.</summary>
    public IReadOnlyList<DayLimitRow> Days { get; } =
        LimitConfig.WeekDays.Select(d => new DayLimitRow(d)).ToList();

    [ObservableProperty]
    private int _editableUsageMinutes;

    [ObservableProperty]
    private ObservableCollection<EventRecord> _eventRecords = [];

    public UserDetailViewModel(UserRow user, Dictionary<string, string> sidToUsername, Action navigateBack)
    {
        User = user;
        _sidToUsername = sidToUsername;
        _navigateBack = navigateBack;
    }

    public void LoadAll()
    {
        RefreshUser();
        LoadLimitFields();
        RefreshEvents();
        EditableUsageMinutes = User.TodayMinutesUsed;
    }

    [RelayCommand]
    private void GoBack()
    {
        _navigateBack();
    }

    [RelayCommand]
    private void RefreshUser()
    {
        User.RefreshUsage();
        User.RefreshLimits();
        LoadLimitFields();
        EditableUsageMinutes = User.TodayMinutesUsed;
    }

    [RelayCommand]
    private void RefreshEvents()
    {
        var events = EventRepository.GetEvents(userSid: User.Sid);
        foreach (var evt in events)
        {
            evt.Username = _sidToUsername.TryGetValue(evt.UserSid, out var name) ? name : evt.UserSid;
        }
        EventRecords = new ObservableCollection<EventRecord>(events);
    }

    [RelayCommand]
    private void SetUsage()
    {
        if (EditableUsageMinutes < 0)
        {
            MessageBox.Show("Usage minutes cannot be negative.", "Validation Error",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var today = DateOnly.FromDateTime(DateTime.Now);
        UsageRepository.SetUsage(User.Id, today, EditableUsageMinutes);
        User.RefreshUsage();
        EditableUsageMinutes = User.TodayMinutesUsed;
    }

    [RelayCommand]
    private void SetLimits()
    {
        var config = new LimitConfig { UserId = User.Id };
        foreach (var row in Days)
        {
            var day = row.TryParse(out var error);
            if (day is null)
            {
                MessageBox.Show(error, "Validation Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            config.Days.Add(day);
        }

        LimitRepository.Upsert(config);
        UserRepository.SetRestricted(User.Id, true);
        User.IsRestricted = true;
        User.RefreshLimits();

        MessageBox.Show("Limits saved successfully.", "Success",
            MessageBoxButton.OK, MessageBoxImage.Information);
    }

    /// <summary>Copies Monday to Tuesday-Friday. Nothing is saved until Set Limits.</summary>
    [RelayCommand]
    private void CopyMondayToWeekdays() => CopyMondayTo(d => d is not (DayOfWeek.Saturday or DayOfWeek.Sunday));

    [RelayCommand]
    private void CopyMondayToAll() => CopyMondayTo(_ => true);

    private void CopyMondayTo(Func<DayOfWeek, bool> include)
    {
        foreach (var row in Days.Skip(1).Where(r => include(r.Day)))
            row.CopyFrom(Days[0]);
    }

    [RelayCommand]
    private void RemoveLimits()
    {
        var result = MessageBox.Show(
            $"Remove all limits for {User.Username}? This will allow unrestricted access.",
            "Confirm Remove Limits", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (result != MessageBoxResult.Yes) return;

        LimitRepository.Delete(User.Id);
        UserRepository.SetRestricted(User.Id, false);
        User.IsRestricted = false;
        User.RefreshLimits();
        LoadLimitFields();
    }

    private void LoadLimitFields()
    {
        var config = LimitRepository.GetByUserId(User.Id);
        foreach (var row in Days)
        {
            if (config is not null)
                row.Load(config.ForDay(row.Day));
            else
                row.CopyFrom(new DayLimitRow(row.Day));
        }
    }
}
