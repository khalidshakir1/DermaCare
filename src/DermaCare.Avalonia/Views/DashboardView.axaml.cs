using Avalonia.Controls;
using Avalonia.Interactivity;
using CommunityToolkit.Mvvm.Input;
using DermaCare.Avalonia.ViewModels;
using DermaCare.Avalonia.Views.Appointments;

namespace DermaCare.Avalonia.Views;

public partial class DashboardView : UserControl
{
    public DashboardView()
    {
        InitializeComponent();
    }

    private async void OpenBookedAppointmentToken_OnClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not DashboardViewModel vm) return;
        var owner = TopLevel.GetTopLevel(this) as Window;
        if (owner is null) return;

        await vm.RefreshBookedAppointmentsAsync();
        var dlg = new BookedAppointmentTokenWindow(vm.BookedAppointments);
        await dlg.ShowDialog(owner);

        if (dlg.SelectedAppointment is not null)
        {
            await ((IAsyncRelayCommand)vm.IssueBookedAppointmentTokenCommand).ExecuteAsync(dlg.SelectedAppointment);
        }
    }
}
