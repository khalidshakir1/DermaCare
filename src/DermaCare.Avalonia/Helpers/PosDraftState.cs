using System.Collections.Generic;
using DermaCare.Avalonia.ViewModels.Billing;
using DermaCare.Core.Models;

namespace DermaCare.Avalonia.Helpers;

/// <summary>
/// Singleton in-memory holder for the active POS billing draft so navigating
/// between tabs never discards in-progress medicines, discounts, or held bills.
/// </summary>
public sealed class PosDraftState
{
    public List<InvoiceItem> LineItems { get; } = new();
    public List<HeldBillDraft> HeldBills { get; } = new();
    public int HoldCounter { get; set; } = 1;

    public int? PreselectedPatientId { get; set; }
    public string? CustomerName { get; set; }
    public string? CustomerPhone { get; set; }
    public string? Notes { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal DiscountPercent { get; set; }
    public string? DiscountReason { get; set; }
    public decimal InitialPaymentAmount { get; set; }
    public PaymentMethod InitialPaymentMethod { get; set; } = PaymentMethod.Cash;
    public bool IsReturnWithoutReceiptMode { get; set; }
    public string ReturnReason { get; set; } = string.Empty;

    public void ClearActiveDraft()
    {
        LineItems.Clear();
        PreselectedPatientId = null;
        CustomerName = null;
        CustomerPhone = null;
        Notes = null;
        DiscountAmount = 0m;
        DiscountPercent = 0m;
        DiscountReason = null;
        InitialPaymentAmount = 0m;
        InitialPaymentMethod = PaymentMethod.Cash;
        IsReturnWithoutReceiptMode = false;
        ReturnReason = string.Empty;
    }

    public void ClearAll()
    {
        ClearActiveDraft();
        HeldBills.Clear();
        HoldCounter = 1;
    }
}
