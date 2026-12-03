using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DermaCare.Core.Models;

namespace DermaCare.Avalonia.Helpers;

public static class ReceiptPrintHelper
{
    public static Task ShowTokenSlipAsync(Appointment appointment, ClinicProfile? clinic)
    {
        try
        {
            var tempPath = Path.Combine(
                Path.GetTempPath(),
                $"DermaCare_Token_{appointment.TokenNumber}_{DateTime.Now:HHmmss}.pdf");
            SalesSlipPdfExporter.ExportTokenSlip(appointment, clinic, tempPath);

            if (OperatingSystem.IsMacOS())
            {
                var lp = Process.Start(new ProcessStartInfo("lp", $"\"{tempPath}\"")
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                });
                lp?.WaitForExit(3000);
                if (lp is not null && lp.ExitCode == 0)
                    return Task.CompletedTask;
            }
            else if (OperatingSystem.IsWindows())
            {
                Process.Start(new ProcessStartInfo(tempPath)
                {
                    Verb = "print",
                    UseShellExecute = true,
                    CreateNoWindow = true
                });
                return Task.CompletedTask;
            }

            Process.Start(new ProcessStartInfo(tempPath) { UseShellExecute = true });
            return Task.CompletedTask;
        }
        catch
        {
            var clinicName = clinic?.ClinicName ?? "DermaCare Clinic";
            var doctorName = appointment.Doctor?.User?.FullName ?? "Attending Doctor";
            var patientName = string.IsNullOrWhiteSpace(appointment.DisplayPatientName)
                ? "Walk-In Patient"
                : appointment.DisplayPatientName;

            var message =
                $"{clinicName}\n" +
                $"Token: {appointment.TokenNumber}\n" +
                $"Patient: {patientName}\n" +
                $"Doctor: {doctorName}\n" +
                $"Date: {appointment.AppointmentDate:dd MMM yyyy} {appointment.AppointmentTime:hh\\:mm}";

            return DialogHelper.ShowWarningAsync("Token Slip", message);
        }
    }

    public static Task ShowBillSlipAsync(
        Invoice invoice,
        ClinicProfile? clinic,
        string? staffName = null,
        string? customerPhone = null,
        decimal? cashTendered = null,
        IFileDialogService? fileDialogService = null)
    {
        return Dispatcher.UIThread.InvokeAsync(async () =>
        {
            var owner = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;

            var clinicName = string.IsNullOrWhiteSpace(clinic?.ClinicName) ? "DERMACARE CLINIC" : clinic!.ClinicName.ToUpperInvariant();
            var billNo = string.IsNullOrWhiteSpace(invoice.BillNumber) ? $"{invoice.InvoiceId}" : invoice.BillNumber;
            var payMethod = invoice.Payments.LastOrDefault()?.Method.ToString().ToUpperInvariant() ?? "CASH";
            var saleType = invoice.PaidAmount > 0 ? $"{payMethod} SALE" : "CREDIT / UNPAID";
            var dated = invoice.IssuedAt.ToLocalTime().ToString("dd-MMM-yyyy  h:mm tt");
            var user = string.IsNullOrWhiteSpace(staffName) ? "ADMIN" : staffName.ToUpperInvariant();
            var toName = string.IsNullOrWhiteSpace(invoice.DisplayCustomerName) ? "Cash Sales Customer" : invoice.DisplayCustomerName;
            var toPhone = !string.IsNullOrWhiteSpace(customerPhone) ? customerPhone : (invoice.Patient?.Phone ?? string.Empty);

            var paid = cashTendered is > 0 ? cashTendered.Value : invoice.PaidAmount;
            var balanceOrChange = paid >= invoice.TotalAmount ? paid - invoice.TotalAmount : invoice.BalanceDue;
            var balanceLabel = paid > invoice.TotalAmount ? "Your Balance:" : "Balance Due:";

            var receiptPanel = new StackPanel
            {
                Spacing = 4,
                Background = Brushes.White
            };

            receiptPanel.Children.Add(new TextBlock
            {
                Text = "Sales Slip",
                FontSize = 16,
                FontWeight = FontWeight.Bold,
                Foreground = Brushes.Black,
                TextDecorations = TextDecorations.Underline,
                HorizontalAlignment = HorizontalAlignment.Center
            });

            receiptPanel.Children.Add(new TextBlock
            {
                Text = clinicName,
                FontSize = 15,
                FontWeight = FontWeight.Bold,
                Foreground = Brushes.Black,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 6, 0, 0)
            });

            if (!string.IsNullOrWhiteSpace(clinic?.Address))
            {
                receiptPanel.Children.Add(new TextBlock
                {
                    Text = clinic!.Address.ToUpperInvariant(),
                    FontSize = 11,
                    Foreground = Brushes.Black,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    TextWrapping = TextWrapping.Wrap
                });
            }

            if (!string.IsNullOrWhiteSpace(clinic?.Phone))
            {
                receiptPanel.Children.Add(new TextBlock
                {
                    Text = $"PH#: {clinic!.Phone}",
                    FontSize = 11,
                    Foreground = Brushes.Black,
                    HorizontalAlignment = HorizontalAlignment.Center
                });
            }

            receiptPanel.Children.Add(MakeRule());

            var metaGrid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,*")
            };
            metaGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            metaGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            metaGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));

            AddMetaCell(metaGrid, 0, 0, $"Inv: {billNo}");
            AddMetaCell(metaGrid, 0, 1, $"Dated: {dated}");
            AddMetaCell(metaGrid, 1, 0, $"Type: {saleType}");
            AddMetaCell(metaGrid, 1, 1, $"User: {user}");
            AddMetaCell(metaGrid, 2, 0, $"To: {toName}");
            AddMetaCell(metaGrid, 2, 1, $"Ph: {toPhone}");
            receiptPanel.Children.Add(metaGrid);

            receiptPanel.Children.Add(MakeRule());

            // Items Header
            var itemsGrid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("48,*,60,48,68")
            };
            itemsGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            AddTableCell(itemsGrid, 0, 0, "Qty", true, TextAlignment.Left);
            AddTableCell(itemsGrid, 0, 1, "Item", true, TextAlignment.Left);
            AddTableCell(itemsGrid, 0, 2, "Rate", true, TextAlignment.Right);
            AddTableCell(itemsGrid, 0, 3, "Dis", true, TextAlignment.Right);
            AddTableCell(itemsGrid, 0, 4, "Total", true, TextAlignment.Right);

            var rIdx = 1;
            foreach (var item in invoice.Items)
            {
                itemsGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                AddTableCell(itemsGrid, rIdx, 0, $"{item.Quantity:N2}", false, TextAlignment.Left);
                AddTableCell(itemsGrid, rIdx, 1, item.Description, false, TextAlignment.Left);
                AddTableCell(itemsGrid, rIdx, 2, $"{item.UnitPrice:N2}", false, TextAlignment.Right);
                AddTableCell(itemsGrid, rIdx, 3, item.EffectiveDiscount > 0 ? $"{item.EffectiveDiscount:N2}" : string.Empty, false, TextAlignment.Right);
                AddTableCell(itemsGrid, rIdx, 4, $"{item.LineTotal:N2}", false, TextAlignment.Right);
                rIdx++;
            }
            receiptPanel.Children.Add(itemsGrid);

            receiptPanel.Children.Add(MakeRule());

            // Totals
            var totalsGrid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto,100")
            };
            for (var i = 0; i < 5; i++)
                totalsGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));

            AddTableCell(totalsGrid, 0, 0, $"Items Count: {invoice.Items.Count}", false, TextAlignment.Left);
            AddTableCell(totalsGrid, 0, 1, "Gross Total:", false, TextAlignment.Right);
            AddTableCell(totalsGrid, 0, 2, $"Rs {invoice.Subtotal:N2}", false, TextAlignment.Right);

            AddTableCell(totalsGrid, 1, 1, "Discount:", false, TextAlignment.Right);
            AddTableCell(totalsGrid, 1, 2, $"Rs {invoice.DiscountAmount:N2}", false, TextAlignment.Right);

            AddTableCell(totalsGrid, 2, 1, "Net Total:", true, TextAlignment.Right, 13);
            AddTableCell(totalsGrid, 2, 2, $"Rs {invoice.TotalAmount:N2}", true, TextAlignment.Right, 13);

            AddTableCell(totalsGrid, 3, 1, "You Paid:", true, TextAlignment.Right);
            AddTableCell(totalsGrid, 3, 2, $"Rs {paid:N2}", false, TextAlignment.Right);

            AddTableCell(totalsGrid, 4, 1, balanceLabel, true, TextAlignment.Right);
            AddTableCell(totalsGrid, 4, 2, $"Rs {balanceOrChange:N2}", false, TextAlignment.Right);

            receiptPanel.Children.Add(totalsGrid);
            receiptPanel.Children.Add(MakeRule());

            receiptPanel.Children.Add(new TextBlock
            {
                Text = "THANK YOU",
                FontSize = 13,
                FontWeight = FontWeight.Bold,
                Foreground = Brushes.Black,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 4, 0, 0)
            });

            receiptPanel.Children.Add(new TextBlock
            {
                Text = "End of Bill..",
                FontSize = 11,
                Foreground = Brushes.Gray,
                HorizontalAlignment = HorizontalAlignment.Center
            });

            receiptPanel.Children.Add(new TextBlock
            {
                Text = "Powered By DevstackX  0318-0474733",
                FontSize = 10,
                FontWeight = FontWeight.SemiBold,
                Foreground = Brushes.Black,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 4, 0, 0)
            });

            var statusText = new TextBlock
            {
                Foreground = Brush.Parse("#00796B"),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap
            };

            var printButton = new Button
            {
                Content = "Print Bill"
            };
            printButton.Classes.Add("primary");

            var savePdfButton = new Button
            {
                Content = "Save PDF",
                IsVisible = fileDialogService is not null
            };

            var closeButton = new Button
            {
                Content = "Close",
                MinWidth = 80
            };

            var dialog = new Window
            {
                Title = $"Sales Slip — {billNo}",
                Width = 420,
                MaxHeight = 720,
                SizeToContent = SizeToContent.Height,
                WindowStartupLocation = owner is not null
                    ? WindowStartupLocation.CenterOwner
                    : WindowStartupLocation.CenterScreen,
                Content = new DockPanel
                {
                    Margin = new Thickness(16),
                    Children =
                    {
                        new StackPanel
                        {
                            Spacing = 8,
                            [DockPanel.DockProperty] = Dock.Bottom,
                            Margin = new Thickness(0, 12, 0, 0),
                            Children =
                            {
                                statusText,
                                new StackPanel
                                {
                                    Orientation = Orientation.Horizontal,
                                    HorizontalAlignment = HorizontalAlignment.Right,
                                    Spacing = 8,
                                    Children = { printButton, savePdfButton, closeButton }
                                }
                            }
                        },
                        new ScrollViewer
                        {
                            VerticalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                            Content = new Border
                            {
                                Background = Brushes.White,
                                BorderBrush = Brush.Parse("#D1D5DB"),
                                BorderThickness = new Thickness(1),
                                CornerRadius = new CornerRadius(6),
                                Padding = new Thickness(16),
                                Child = receiptPanel
                            }
                        }
                    }
                }
            };

            printButton.Click += (_, _) =>
            {
                try
                {
                    var tempPath = PrintSalesSlipToOs(invoice, clinic, staffName, toPhone, paid);
                    statusText.Text = $"Opened printable Sales Slip ({Path.GetFileName(tempPath)}). Press Cmd+P / Ctrl+P to print.";
                }
                catch (Exception ex)
                {
                    statusText.Text = $"Could not open print preview: {ex.Message}";
                }
            };

            savePdfButton.Click += async (_, _) =>
            {
                if (fileDialogService is null) return;
                try
                {
                    var path = await fileDialogService.SaveFileAsync(
                        "Save Sales Slip PDF",
                        $"{billNo}.pdf",
                        "pdf",
                        "PDF Files",
                        "pdf");
                    if (string.IsNullOrWhiteSpace(path)) return;
                    SalesSlipPdfExporter.ExportSalesSlip(invoice, clinic, path, staffName, toPhone, paid);
                    statusText.Text = $"Saved PDF: {path}";
                }
                catch (Exception ex)
                {
                    statusText.Text = $"Could not save PDF: {ex.Message}";
                }
            };

            closeButton.Click += (_, _) => dialog.Close();

            if (owner is not null)
                await dialog.ShowDialog(owner);
            else
                dialog.Show();
        });
    }

    private static Border MakeRule() => new()
    {
        Height = 1,
        Background = Brush.Parse("#9CA3AF"),
        Margin = new Thickness(0, 4, 0, 4)
    };

    private static void AddMetaCell(Grid grid, int row, int col, string text)
    {
        var tb = new TextBlock
        {
            Text = text,
            FontSize = 11.5,
            Foreground = Brushes.Black,
            TextWrapping = TextWrapping.Wrap
        };
        Grid.SetRow(tb, row);
        Grid.SetColumn(tb, col);
        grid.Children.Add(tb);
    }

    private static void AddTableCell(Grid grid, int row, int col, string text, bool bold, TextAlignment align, double fontSize = 11.5)
    {
        var tb = new TextBlock
        {
            Text = text,
            FontSize = fontSize,
            FontWeight = bold ? FontWeight.Bold : FontWeight.Normal,
            Foreground = Brushes.Black,
            TextAlignment = align,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(2, 2, 2, 2)
        };
        Grid.SetRow(tb, row);
        Grid.SetColumn(tb, col);
        grid.Children.Add(tb);
    }

    public static string PrintSalesSlipToOs(
        Invoice invoice,
        ClinicProfile? clinic,
        string? staffName = null,
        string? customerPhone = null,
        decimal? cashTendered = null)
    {
        var billNo = string.IsNullOrWhiteSpace(invoice.BillNumber) ? $"{invoice.InvoiceId}" : invoice.BillNumber;
        var tempPath = Path.Combine(Path.GetTempPath(), $"DermaCare_Slip_{billNo}_{DateTime.Now:HHmmss}.pdf");
        SalesSlipPdfExporter.ExportSalesSlip(invoice, clinic, tempPath, staffName, customerPhone, cashTendered);

        Process.Start(new ProcessStartInfo(tempPath)
        {
            UseShellExecute = true
        });

        return tempPath;
    }

    public static Task ShowPrescriptionSlipAsync(MedicalRecord record, Patient patient, ClinicProfile? clinic)
    {
        var clinicName = clinic?.ClinicName ?? "DermaCare Clinic";
        var sb = new StringBuilder();
        sb.AppendLine(clinicName);
        sb.AppendLine($"Patient: {patient.FullName} ({patient.PatientCode})");
        sb.AppendLine($"Diagnosis: {record.Diagnosis}");
        foreach (var rx in record.Prescriptions)
            sb.AppendLine($"• {rx.DrugName} {rx.Dose} — {rx.Frequency} ({rx.Duration})");

        return DialogHelper.ShowWarningAsync("Prescription", sb.ToString());
    }
}
