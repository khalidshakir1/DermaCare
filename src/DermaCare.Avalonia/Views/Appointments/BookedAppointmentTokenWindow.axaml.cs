using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using DermaCare.Core.Models;

namespace DermaCare.Avalonia.Views.Appointments;

public partial class BookedAppointmentTokenWindow : Window
{
    private readonly List<Appointment> _all = new();

    public Appointment? SelectedAppointment { get; private set; }

    public BookedAppointmentTokenWindow()
    {
        InitializeComponent();
    }

    public BookedAppointmentTokenWindow(IEnumerable<Appointment> bookedAppointments)
    {
        InitializeComponent();
        _all.AddRange(bookedAppointments);
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        var q = SearchBox.Text?.Trim() ?? string.Empty;
        var filtered = string.IsNullOrWhiteSpace(q)
            ? _all
            : _all.Where(a =>
                a.DisplayPatientName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                a.DisplayPatientPhone.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();

        BookedGrid.ItemsSource = filtered;
        if (filtered.Count > 0)
            BookedGrid.SelectedItem = filtered[0];

        EmptyHint.IsVisible = filtered.Count == 0;
        CountLabel.Text = $"{filtered.Count} booked appointment(s) ready for token. Double-click or click Issue Token & Print.";
    }

    private void SearchBox_OnTextChanged(object? sender, TextChangedEventArgs e) => ApplyFilter();

    private void BookedGrid_OnDoubleTapped(object? sender, TappedEventArgs e) => ConfirmSelection();

    private void IssueSelected_OnClick(object? sender, RoutedEventArgs e) => ConfirmSelection();

    private void ConfirmSelection()
    {
        if (BookedGrid.SelectedItem is Appointment appt)
        {
            SelectedAppointment = appt;
            Close();
        }
    }

    private void Cancel_OnClick(object? sender, RoutedEventArgs e)
    {
        SelectedAppointment = null;
        Close();
    }
}
