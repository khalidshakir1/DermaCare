using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace DermaCare.Core.Models;

public enum StockTransactionType
{
    Purchase = 1,
    Dispensed = 2,
    Adjusted = 3,
    Expired = 4,
    Returned = 5
}

public class Medicine : INotifyPropertyChanged
{
    private int _medicineId;
    private string _name = string.Empty;
    private string? _genericName;
    private string? _company;
    private string? _barcode;
    private string _category = "Cream";
    private string _unit = "Tube";
    private int _minStockLevel = 10;
    private decimal _purchasePrice;
    private decimal _sellingPrice;
    private int _currentStock;
    private bool _isActive = true;

    public int MedicineId { get => _medicineId; set => SetField(ref _medicineId, value); }
    public string Name { get => _name; set => SetField(ref _name, value); }
    public string? GenericName { get => _genericName; set => SetField(ref _genericName, value); }
    public string? Company { get => _company; set => SetField(ref _company, value); }
    public string? Barcode { get => _barcode; set => SetField(ref _barcode, value); }
    public string Category { get => _category; set => SetField(ref _category, value); }
    public string Unit { get => _unit; set => SetField(ref _unit, value); }
    public int MinStockLevel { get => _minStockLevel; set => SetField(ref _minStockLevel, value); }
    public decimal PurchasePrice { get => _purchasePrice; set => SetField(ref _purchasePrice, value); }
    public decimal SellingPrice { get => _sellingPrice; set => SetField(ref _sellingPrice, value); }
    public int CurrentStock { get => _currentStock; set => SetField(ref _currentStock, value); }
    public bool IsActive { get => _isActive; set => SetField(ref _isActive, value); }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<MedicineBatch> Batches { get; set; } = new List<MedicineBatch>();
    public ICollection<StockTransaction> Transactions { get; set; } = new List<StockTransaction>();

    public event PropertyChangedEventHandler? PropertyChanged;

    private void SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}

public class MedicineBatch
{
    public int BatchId { get; set; }
    public int MedicineId { get; set; }
    public string BatchNumber { get; set; } = string.Empty;
    public DateTime ExpiryDate { get; set; }
    public DateTime PurchaseDate { get; set; } = DateTime.UtcNow;
    public int QuantityRemaining { get; set; }
    public decimal PurchasePrice { get; set; }
    public string? Supplier { get; set; }

    public Medicine? Medicine { get; set; }
}

public class StockTransaction
{
    public int TransactionId { get; set; }
    public int MedicineId { get; set; }
    public int? BatchId { get; set; }
    public StockTransactionType TransactionType { get; set; }
    public int Quantity { get; set; }
    public DateTime TransactionDate { get; set; } = DateTime.UtcNow;
    public string? Notes { get; set; }
    public int UserId { get; set; }

    public Medicine? Medicine { get; set; }
}
