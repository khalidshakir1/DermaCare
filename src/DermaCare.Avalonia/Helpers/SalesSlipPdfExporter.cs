using System;
using System.Linq;
using DermaCare.Core.Interfaces;
using DermaCare.Core.Models;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;

namespace DermaCare.Avalonia.Helpers;

public static class SalesSlipPdfExporter
{
    public static void ExportTokenSlip(
        Appointment appointment,
        ClinicProfile? clinic,
        string outputPath)
    {
        var doc = new Document();
        var section = doc.AddSection();
        section.PageSetup.PageWidth = Unit.FromMillimeter(80);
        section.PageSetup.PageHeight = Unit.FromMillimeter(120);
        section.PageSetup.LeftMargin = Unit.FromMillimeter(4);
        section.PageSetup.RightMargin = Unit.FromMillimeter(4);
        section.PageSetup.TopMargin = Unit.FromMillimeter(5);
        section.PageSetup.BottomMargin = Unit.FromMillimeter(5);

        var clinicName = string.IsNullOrWhiteSpace(clinic?.ClinicName) ? "DERMACARE CLINIC" : clinic!.ClinicName.ToUpperInvariant();
        var cName = section.AddParagraph(clinicName);
        cName.Format.Alignment = ParagraphAlignment.Center;
        cName.Format.Font.Size = 11;
        cName.Format.Font.Bold = true;

        if (!string.IsNullOrWhiteSpace(clinic?.Phone))
        {
            var ph = section.AddParagraph($"PH#: {clinic!.Phone}");
            ph.Format.Alignment = ParagraphAlignment.Center;
            ph.Format.Font.Size = 8;
        }

        AddDivider(section);

        var lbl = section.AddParagraph("OPD TOKEN SLIP");
        lbl.Format.Alignment = ParagraphAlignment.Center;
        lbl.Format.Font.Size = 9;
        lbl.Format.Font.Bold = true;

        var tok = section.AddParagraph(string.IsNullOrWhiteSpace(appointment.TokenNumber) ? "---" : appointment.TokenNumber);
        tok.Format.Alignment = ParagraphAlignment.Center;
        tok.Format.Font.Size = 24;
        tok.Format.Font.Bold = true;
        tok.Format.SpaceBefore = 4;
        tok.Format.SpaceAfter = 4;

        var patient = string.IsNullOrWhiteSpace(appointment.DisplayPatientName) ? "Walk-In Patient" : appointment.DisplayPatientName;
        var doctor = appointment.Doctor?.User?.FullName ?? "Attending Doctor";

        var p1 = section.AddParagraph($"Patient: {patient}");
        p1.Format.Font.Size = 9;
        var p2 = section.AddParagraph($"Doctor: {doctor}");
        p2.Format.Font.Size = 9;
        var p3 = section.AddParagraph($"Date: {appointment.AppointmentDate:dd-MMM-yyyy}  {appointment.AppointmentTime:hh\\:mm}");
        p3.Format.Font.Size = 8.5;

        AddDivider(section);

        var wait = section.AddParagraph("Please wait for your turn.");
        wait.Format.Alignment = ParagraphAlignment.Center;
        wait.Format.Font.Size = 8.5;
        wait.Format.Font.Bold = true;

        var powered = section.AddParagraph("Powered By DevstackX  0318-0474733");
        powered.Format.Alignment = ParagraphAlignment.Center;
        powered.Format.Font.Size = 7.5;
        powered.Format.Font.Bold = true;
        powered.Format.SpaceBefore = Unit.FromPoint(3);

        var renderer = new PdfDocumentRenderer { Document = doc };
        renderer.RenderDocument();
        renderer.PdfDocument.Save(outputPath);
    }

    public static void ExportSalesSlip(
        Invoice invoice,
        ClinicProfile? clinic,
        string outputPath,
        string? staffName = null,
        string? customerPhone = null,
        decimal? cashTendered = null,
        AppPosSettings? settings = null)
    {
        var template = settings?.ReceiptTemplate ?? ReceiptTemplateKind.Thermal80mm;
        var doc = new Document();
        var section = doc.AddSection();
        if (template == ReceiptTemplateKind.A4)
        {
            section.PageSetup.PageFormat = PageFormat.A4;
            section.PageSetup.LeftMargin = Unit.FromMillimeter(18);
            section.PageSetup.RightMargin = Unit.FromMillimeter(18);
            section.PageSetup.TopMargin = Unit.FromMillimeter(16);
            section.PageSetup.BottomMargin = Unit.FromMillimeter(16);
        }
        else if (template == ReceiptTemplateKind.A5)
        {
            section.PageSetup.PageFormat = PageFormat.A5;
            section.PageSetup.LeftMargin = Unit.FromMillimeter(12);
            section.PageSetup.RightMargin = Unit.FromMillimeter(12);
            section.PageSetup.TopMargin = Unit.FromMillimeter(12);
            section.PageSetup.BottomMargin = Unit.FromMillimeter(12);
        }
        else
        {
            section.PageSetup.PageWidth = Unit.FromMillimeter(80);
            section.PageSetup.PageHeight = Unit.FromMillimeter(210);
            section.PageSetup.LeftMargin = Unit.FromMillimeter(4);
            section.PageSetup.RightMargin = Unit.FromMillimeter(4);
            section.PageSetup.TopMargin = Unit.FromMillimeter(5);
            section.PageSetup.BottomMargin = Unit.FromMillimeter(5);
        }

        // Header: Sales Slip
        var slipTitle = section.AddParagraph("Sales Slip");
        slipTitle.Format.Alignment = ParagraphAlignment.Center;
        slipTitle.Format.Font.Size = 13;
        slipTitle.Format.Font.Bold = true;
        slipTitle.Format.Font.Underline = Underline.Single;
        slipTitle.Format.SpaceAfter = 6;

        // Clinic Name, Address, Phone
        var clinicName = string.IsNullOrWhiteSpace(clinic?.ClinicName) ? "DERMACARE CLINIC" : clinic!.ClinicName.ToUpperInvariant();
        var cName = section.AddParagraph(clinicName);
        cName.Format.Alignment = ParagraphAlignment.Center;
        cName.Format.Font.Size = 12;
        cName.Format.Font.Bold = true;

        if (!string.IsNullOrWhiteSpace(clinic?.Address))
        {
            var addr = section.AddParagraph(clinic!.Address.ToUpperInvariant());
            addr.Format.Alignment = ParagraphAlignment.Center;
            addr.Format.Font.Size = 8.5;
        }

        if (!string.IsNullOrWhiteSpace(clinic?.Phone))
        {
            var ph = section.AddParagraph($"PH#: {clinic!.Phone}");
            ph.Format.Alignment = ParagraphAlignment.Center;
            ph.Format.Font.Size = 8.5;
        }

        AddDivider(section);

        var billNo = string.IsNullOrWhiteSpace(invoice.BillNumber) ? $"{invoice.InvoiceId}" : invoice.BillNumber;
        var payMethod = invoice.Payments.LastOrDefault()?.Method.ToString().ToUpperInvariant() ?? "CASH";
        var saleType = invoice.PaidAmount > 0 ? $"{payMethod} SALE" : "CREDIT / UNPAID";
        var dated = invoice.IssuedAt.ToLocalTime().ToString("dd-MMM-yyyy  h:mm tt");
        var user = string.IsNullOrWhiteSpace(staffName) ? "ADMIN" : staffName.ToUpperInvariant();
        var toName = string.IsNullOrWhiteSpace(invoice.DisplayCustomerName) ? "Cash Sales Customer" : invoice.DisplayCustomerName;
        var toPhone = !string.IsNullOrWhiteSpace(customerPhone)
            ? customerPhone
            : (invoice.Patient?.Phone ?? string.Empty);

        var meta = section.AddTable();
        meta.Borders.Visible = false;
        meta.AddColumn("3.8cm");
        meta.AddColumn("3.4cm");

        var r1 = meta.AddRow();
        r1.Cells[0].AddParagraph($"Inv: {billNo}").Format.Font.Size = 8.5;
        r1.Cells[1].AddParagraph($"Dated: {dated}").Format.Font.Size = 8;

        var r2 = meta.AddRow();
        r2.Cells[0].AddParagraph($"Type: {saleType}").Format.Font.Size = 8.5;
        r2.Cells[1].AddParagraph($"User: {user}").Format.Font.Size = 8.5;

        var r3 = meta.AddRow();
        r3.Cells[0].AddParagraph($"To: {toName}").Format.Font.Size = 8.5;
        r3.Cells[1].AddParagraph($"Ph: {toPhone}").Format.Font.Size = 8.5;

        AddDivider(section);

        // 5-column Items Table: Qty | Item | Rate | Dis | Total
        var table = section.AddTable();
        table.Borders.Visible = false;
        table.AddColumn("1.0cm");
        table.AddColumn("2.8cm");
        table.AddColumn("1.2cm");
        table.AddColumn("0.9cm");
        table.AddColumn("1.3cm");

        var hdr = table.AddRow();
        hdr.Borders.Bottom.Width = 0.75;
        hdr.Borders.Top.Width = 0.75;
        SetCell(hdr.Cells[0], "Qty", true, ParagraphAlignment.Left, 8.5);
        SetCell(hdr.Cells[1], "Item", true, ParagraphAlignment.Left, 8.5);
        SetCell(hdr.Cells[2], "Rate", true, ParagraphAlignment.Right, 8.5);
        SetCell(hdr.Cells[3], "Dis", true, ParagraphAlignment.Right, 8.5);
        SetCell(hdr.Cells[4], "Total", true, ParagraphAlignment.Right, 8.5);

        foreach (var item in invoice.Items)
        {
            var row = table.AddRow();
            row.Borders.Bottom.Width = 0.25;
            row.Borders.Bottom.Style = BorderStyle.DashSmallGap;
            SetCell(row.Cells[0], $"{item.Quantity:N2}", false, ParagraphAlignment.Left, 8);
            SetCell(row.Cells[1], item.Description, false, ParagraphAlignment.Left, 8);
            SetCell(row.Cells[2], $"{item.UnitPrice:N2}", false, ParagraphAlignment.Right, 8);
            SetCell(row.Cells[3], item.EffectiveDiscount > 0 ? $"{item.EffectiveDiscount:N2}" : string.Empty, false, ParagraphAlignment.Right, 8);
            SetCell(row.Cells[4], $"{item.LineTotal:N2}", false, ParagraphAlignment.Right, 8);
        }

        var paid = cashTendered is > 0 ? cashTendered.Value : invoice.PaidAmount;
        var balanceOrChange = paid >= invoice.TotalAmount
            ? paid - invoice.TotalAmount
            : invoice.BalanceDue;
        var balanceLabel = paid > invoice.TotalAmount ? "Your Balance:" : "Balance Due:";

        var totals = section.AddTable();
        totals.Borders.Visible = false;
        totals.AddColumn("2.3cm");
        totals.AddColumn("2.5cm");
        totals.AddColumn("2.4cm");

        var t1 = totals.AddRow();
        t1.Cells[0].AddParagraph($"Items Count: {invoice.Items.Count}").Format.Font.Size = 8;
        SetCell(t1.Cells[1], "Gross Total:", false, ParagraphAlignment.Right, 8.5);
        SetCell(t1.Cells[2], $"Rs {invoice.Subtotal:N2}", false, ParagraphAlignment.Right, 8.5);

        var t2 = totals.AddRow();
        SetCell(t2.Cells[1], "Discount:", false, ParagraphAlignment.Right, 8.5);
        SetCell(t2.Cells[2], $"Rs {invoice.DiscountAmount:N2}", false, ParagraphAlignment.Right, 8.5);

        var t3 = totals.AddRow();
        t3.Borders.Top.Width = 0.5;
        SetCell(t3.Cells[1], "Net Total:", true, ParagraphAlignment.Right, 9.5);
        SetCell(t3.Cells[2], $"Rs {invoice.TotalAmount:N2}", true, ParagraphAlignment.Right, 9.5);

        var t4 = totals.AddRow();
        SetCell(t4.Cells[1], "You Paid:", true, ParagraphAlignment.Right, 8.5);
        SetCell(t4.Cells[2], $"Rs {paid:N2}", false, ParagraphAlignment.Right, 8.5);

        var t5 = totals.AddRow();
        t5.Borders.Top.Width = 0.25;
        SetCell(t5.Cells[1], balanceLabel, true, ParagraphAlignment.Right, 8.5);
        SetCell(t5.Cells[2], $"Rs {balanceOrChange:N2}", false, ParagraphAlignment.Right, 8.5);

        AddDivider(section);

        var thanks = section.AddParagraph("THANK YOU");
        thanks.Format.Alignment = ParagraphAlignment.Center;
        thanks.Format.Font.Size = 9.5;
        thanks.Format.Font.Bold = true;

        var footerText = string.IsNullOrWhiteSpace(settings?.ReceiptFooterText)
            ? "End of Bill.."
            : settings!.ReceiptFooterText;
        var end = section.AddParagraph(footerText);
        end.Format.Alignment = ParagraphAlignment.Center;
        end.Format.Font.Size = 8;

        var devstack = section.AddParagraph("Powered By DevstackX  0318-0474733");
        devstack.Format.Alignment = ParagraphAlignment.Center;
        devstack.Format.Font.Size = 7.5;
        devstack.Format.Font.Bold = true;
        devstack.Format.SpaceBefore = Unit.FromPoint(3);

        var renderer = new PdfDocumentRenderer { Document = doc };
        renderer.RenderDocument();
        renderer.PdfDocument.Save(outputPath);
    }

    private static void AddDivider(Section section)
    {
        var p = section.AddParagraph("----------------------------------------------------------------");
        p.Format.Alignment = ParagraphAlignment.Center;
        p.Format.Font.Size = 7;
        p.Format.SpaceBefore = 2;
        p.Format.SpaceAfter = 2;
    }

    private static void SetCell(Cell cell, string text, bool bold, ParagraphAlignment align, double size)
    {
        var p = cell.AddParagraph(text);
        p.Format.Alignment = align;
        p.Format.Font.Size = size;
        p.Format.Font.Bold = bold;
    }

    public static void ExportFullClinicA4Report(
        ClinicProfile? clinic,
        DateTime fromDate,
        DateTime toDate,
        ClinicReportSummary summary,
        System.Collections.Generic.IReadOnlyList<Medicine> medicines,
        System.Collections.Generic.IReadOnlyList<MedicineBatch> expiringBatches,
        System.Collections.Generic.IReadOnlyList<Patient> patients,
        System.Collections.Generic.IReadOnlyList<User> users,
        System.Collections.Generic.IReadOnlyList<AuditLog> auditLogs,
        string outputPath)
    {
        var doc = new Document();
        var section = doc.AddSection();
        section.PageSetup.PageFormat = PageFormat.A4;
        section.PageSetup.LeftMargin = Unit.FromMillimeter(15);
        section.PageSetup.RightMargin = Unit.FromMillimeter(15);
        section.PageSetup.TopMargin = Unit.FromMillimeter(14);
        section.PageSetup.BottomMargin = Unit.FromMillimeter(14);

        var clinicTitle = string.IsNullOrWhiteSpace(clinic?.ClinicName) ? "DermaCare Clinic" : clinic!.ClinicName;
        var h1 = section.AddParagraph($"{clinicTitle} — Comprehensive Medical & Clinic Report (A4)");
        h1.Format.Font.Size = 14;
        h1.Format.Font.Bold = true;
        h1.Format.SpaceAfter = 2;

        var sub = section.AddParagraph($"Period: {fromDate:dd/MM/yyyy} – {toDate:dd/MM/yyyy}   |   Generated: {DateTime.Now:dd/MM/yyyy HH:mm}");
        sub.Format.Font.Size = 9;
        sub.Format.SpaceAfter = 8;

        // 1. Sales & Visits Summary
        var sec1 = section.AddParagraph("1. Sales, Revenue & Visits Summary");
        sec1.Format.Font.Size = 11;
        sec1.Format.Font.Bold = true;
        sec1.Format.SpaceBefore = 4;
        sec1.Format.SpaceAfter = 3;

        var walkIns = summary.Appointments.Count(a => a.Type == AppointmentType.WalkIn);
        var booked = summary.Appointments.Count(a => a.Type != AppointmentType.WalkIn);
        section.AddParagraph(
            $"Total Billed: Rs. {summary.TotalBilled:N0}   |   Collected: Rs. {summary.TotalCollected:N0}   |   Bills: {summary.Invoices.Count}   |   " +
            $"Visits: {summary.TotalAppointments} (Walk-In: {walkIns}, Booked: {booked}, Completed: {summary.CompletedAppointments})   |   Patients: {patients.Count}")
            .Format.Font.Size = 9;

        // 2. Inventory & Low Stock Summary
        var sec2 = section.AddParagraph("2. Stock Valuation & Low-Stock Summary");
        sec2.Format.Font.Size = 11;
        sec2.Format.Font.Bold = true;
        sec2.Format.SpaceBefore = 8;
        sec2.Format.SpaceAfter = 3;

        var stockValue = medicines.Sum(m => m.CurrentStock * m.PurchasePrice);
        var lowStock = medicines.Where(m => m.CurrentStock <= m.MinStockLevel).ToList();
        section.AddParagraph(
            $"Total Medicines: {medicines.Count}   |   Total Cost Value: Rs. {stockValue:N0}   |   Low Stock Items: {lowStock.Count}   |   Expiring Soon: {expiringBatches.Count}")
            .Format.Font.Size = 9;

        var stockTbl = section.AddTable();
        stockTbl.Borders.Width = 0.5;
        stockTbl.AddColumn("6.2cm");
        stockTbl.AddColumn("2.5cm");
        stockTbl.AddColumn("2.0cm");
        stockTbl.AddColumn("2.2cm");
        stockTbl.AddColumn("2.5cm");
        stockTbl.AddColumn("2.6cm");
        var sh = stockTbl.AddRow();
        sh.Shading.Color = Colors.WhiteSmoke;
        SetCell(sh.Cells[0], "Medicine", true, ParagraphAlignment.Left, 8.5);
        SetCell(sh.Cells[1], "Category", true, ParagraphAlignment.Left, 8.5);
        SetCell(sh.Cells[2], "Stock", true, ParagraphAlignment.Right, 8.5);
        SetCell(sh.Cells[3], "Buy (Rs.)", true, ParagraphAlignment.Right, 8.5);
        SetCell(sh.Cells[4], "Sell (Rs.)", true, ParagraphAlignment.Right, 8.5);
        SetCell(sh.Cells[5], "Value (Rs.)", true, ParagraphAlignment.Right, 8.5);

        foreach (var m in medicines.Take(40))
        {
            var r = stockTbl.AddRow();
            SetCell(r.Cells[0], m.Name, false, ParagraphAlignment.Left, 8);
            SetCell(r.Cells[1], m.Category, false, ParagraphAlignment.Left, 8);
            SetCell(r.Cells[2], m.CurrentStock.ToString(), false, ParagraphAlignment.Right, 8);
            SetCell(r.Cells[3], $"{m.PurchasePrice:N0}", false, ParagraphAlignment.Right, 8);
            SetCell(r.Cells[4], $"{m.SellingPrice:N0}", false, ParagraphAlignment.Right, 8);
            SetCell(r.Cells[5], $"{m.CurrentStock * m.PurchasePrice:N0}", false, ParagraphAlignment.Right, 8);
        }

        // 3. Staff & Recent Audit Logs
        var sec3 = section.AddParagraph($"3. Staff Users ({users.Count}) & Recent Audit Logs ({auditLogs.Count})");
        sec3.Format.Font.Size = 11;
        sec3.Format.Font.Bold = true;
        sec3.Format.SpaceBefore = 8;
        sec3.Format.SpaceAfter = 3;

        foreach (var log in auditLogs.Take(15))
        {
            section.AddParagraph($"{log.Timestamp:dd/MM/yyyy HH:mm}  |  User #{log.UserId}  |  {log.Action}  |  {log.TableName} (#{log.RecordId})")
                .Format.Font.Size = 8;
        }

        var footer = section.AddParagraph("Powered By DevstackX  0318-0474733");
        footer.Format.Alignment = ParagraphAlignment.Center;
        footer.Format.Font.Size = 8.5;
        footer.Format.Font.Bold = true;
        footer.Format.SpaceBefore = Unit.FromPoint(12);

        var renderer = new PdfDocumentRenderer { Document = doc };
        renderer.RenderDocument();
        renderer.PdfDocument.Save(outputPath);
    }
}
