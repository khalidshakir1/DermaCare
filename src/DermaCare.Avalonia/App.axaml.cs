using System;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using DermaCare.Avalonia.Helpers;
using DermaCare.Avalonia.ViewModels;
using DermaCare.Avalonia.ViewModels.Appointments;
using DermaCare.Avalonia.ViewModels.Auth;
using DermaCare.Avalonia.ViewModels.Billing;
using DermaCare.Avalonia.ViewModels.Doctors;
using DermaCare.Avalonia.ViewModels.Inventory;
using DermaCare.Avalonia.ViewModels.MedicalRecords;
using DermaCare.Avalonia.ViewModels.Patients;
using DermaCare.Avalonia.ViewModels.Reports;
using DermaCare.Avalonia.ViewModels.Settings;
using DermaCare.Avalonia.Views;
using DermaCare.Core.Interfaces;
using DermaCare.Core.Services;
using DermaCare.Data;
using DermaCare.Data.Repositories;
using DermaCare.Reports;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PdfSharp.Fonts;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace DermaCare.Avalonia;

public partial class App : Application
{
    public static IServiceProvider Services { get; private set; } = null!;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        GlobalFontSettings.FontResolver ??= new CrossPlatformFontResolver();
        ConfigureCulture();
        ConfigureLogging();

        var configuration = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: false, reloadOnChange: true)
            .Build();

        var services = new ServiceCollection();
        ConfigureServices(services, configuration);
        Services = services.BuildServiceProvider();

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownRequested += (_, _) =>
            {
                try
                {
                    Services.GetService<CloudAutoSyncManager>()?.FlushAsync(TimeSpan.FromSeconds(3)).GetAwaiter().GetResult();
                    Services.GetService<CloudAutoSyncManager>()?.Dispose();
                }
                catch { }
                Log.CloseAndFlush();
            };
            desktop.ShutdownMode = global::Avalonia.Controls.ShutdownMode.OnExplicitShutdown;
            var splash = new SplashWindow();
            desktop.MainWindow = splash;
            splash.Show();
            _ = InitializeDatabaseAsync(configuration);
            splash.StartAndTransition(() =>
            {
                var main = Services.GetRequiredService<MainWindow>();
                desktop.MainWindow = main;
                desktop.ShutdownMode = global::Avalonia.Controls.ShutdownMode.OnMainWindowClose;
                main.Show();
                splash.Close();
            });
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static void ConfigureCulture()
    {
        var pkCulture = (CultureInfo)CultureInfo.GetCultureInfo("en-PK").Clone();
        pkCulture.NumberFormat.CurrencySymbol = "Rs. ";
        pkCulture.NumberFormat.CurrencyPositivePattern = 0;
        pkCulture.DateTimeFormat.ShortDatePattern = "dd/MM/yyyy";
        pkCulture.DateTimeFormat.LongDatePattern = "dd MMM yyyy";
        CultureInfo.DefaultThreadCurrentCulture = pkCulture;
        CultureInfo.DefaultThreadCurrentUICulture = pkCulture;
    }

    private sealed class ThreadIdEnricher : ILogEventEnricher
    {
        public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory) =>
            logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty("ThreadId", Environment.CurrentManagedThreadId));
    }

    private static void ConfigureLogging()
    {
        var logsDir = RetentionHelper.GetLogsDirectory();
        var logPath = Path.Combine(logsDir, "dermacare-.txt");

        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .Enrich.With(new ThreadIdEnricher())
            .WriteTo.File(
                logPath,
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: RetentionHelper.DefaultRetentionDays,
                outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] [T{ThreadId}] {Message:lj}{NewLine}{Exception}")
            .CreateLogger();

        var (logsDeleted, logsRetained) = RetentionHelper.CleanupOldFiles(
            logsDir,
            RetentionHelper.DefaultRetentionDays,
            f => f.Extension.Equals(".txt", StringComparison.OrdinalIgnoreCase) ||
                 f.Extension.Equals(".log", StringComparison.OrdinalIgnoreCase));

        var (bkpDeleted, bkpRetained) = RetentionHelper.CleanupOldFiles(
            RetentionHelper.GetBackupsDirectory(),
            RetentionHelper.DefaultRetentionDays,
            f => f.Name.StartsWith("dermacare-backup-", StringComparison.OrdinalIgnoreCase) &&
                 f.Extension.Equals(".db", StringComparison.OrdinalIgnoreCase),
            excludeFullPath: DatabaseInitializer.GetSqliteDatabasePath());

        Log.Information(
            "[Retention] Startup cleanup (10-day policy): Logs deleted={LogsDeleted}, retained={LogsRetained}; Backups deleted={BackupsDeleted}, retained={BackupsRetained}",
            logsDeleted, logsRetained, bkpDeleted, bkpRetained);

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
            {
                Log.Error(ex, "Unhandled application exception.");
            }
        };

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Log.Error(args.Exception, "Unobserved task exception.");
            args.SetObserved();
        };
    }

    private static async Task InitializeDatabaseAsync(IConfiguration configuration)
    {
        try
        {
            var provider = configuration["DatabaseProvider"] ?? "Sqlite";
            var useSqlite = !string.Equals(provider, "SqlServer", StringComparison.OrdinalIgnoreCase);

            using var scope = Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<DermaDbContext>();
            await DatabaseInitializer.InitializeAsync(db, useSqlite);
            if (useSqlite)
            {
                var posStore = scope.ServiceProvider.GetRequiredService<PharmacyPosStore>();
                await DatabaseInitializer.SeedBundledCatalogAsync(posStore);
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Database initialization failed on startup.");
            await DialogHelper.ShowWarningAsync(
                "DermaCare Startup Warning",
                $"Could not initialize database: {ex.Message}");
        }
    }

    private static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddLogging(builder => builder.AddSerilog(dispose: true));

        var provider = configuration["DatabaseProvider"] ?? "Sqlite";
        if (string.Equals(provider, "SqlServer", StringComparison.OrdinalIgnoreCase))
        {
            var connStr = configuration.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("DefaultConnection is missing.");
            services.AddDbContext<DermaDbContext>(options => options.UseSqlServer(connStr));
        }
        else
        {
            var dbPath = DatabaseInitializer.GetSqliteDatabasePath();
            services.AddDbContext<DermaDbContext>(options => options.UseSqlite($"Data Source={dbPath}"));
        }

        // Repositories
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IPatientRepository, PatientRepository>();
        services.AddScoped<IDoctorRepository, DoctorRepository>();
        if (string.Equals(provider, "SqlServer", StringComparison.OrdinalIgnoreCase))
            services.AddScoped<IAppointmentRepository, AppointmentRepository>();
        else
            services.AddScoped<IAppointmentRepository, SqliteAppointmentRepository>();
        services.AddScoped<IMedicalRecordRepository, MedicalRecordRepository>();
        if (string.Equals(provider, "SqlServer", StringComparison.OrdinalIgnoreCase))
            services.AddScoped<IBillingRepository, BillingRepository>();
        else
            services.AddScoped<IBillingRepository, SqliteBillingRepository>();

        // Session & Services
        services.AddSingleton<ICurrentSession, CurrentSession>();
        services.AddSingleton<ILicenseService, StubLicenseService>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IPatientService, PatientService>();
        services.AddScoped<IDoctorService, DoctorService>();
        services.AddScoped<IAppointmentService, AppointmentService>();
        services.AddScoped<IMedicalRecordService, MedicalRecordService>();
        services.AddScoped<IBillingService, BillingService>();
        if (string.Equals(provider, "SqlServer", StringComparison.OrdinalIgnoreCase))
            services.AddScoped<IReportService, ReportService>();
        else
            services.AddScoped<IReportService, SqliteReportService>();
        services.AddScoped<IAdminService, AdminService>();
        services.AddScoped<IInventoryService, InventoryService>();
        services.AddSingleton<PdfReportExporter>();
        services.AddSingleton<ExcelReportExporter>();

        // Navigation, Dialogs & ViewModels
        services.AddSingleton<PharmacyPosStore>();
        services.AddSingleton<PosDraftState>();
        services.AddSingleton<CloudAutoSyncManager>();
        services.AddSingleton<INavigationService, NavigationService>();
        services.AddSingleton<IFileDialogService, FileDialogService>();
        services.AddSingleton<MainViewModel>();
        services.AddTransient<LoginViewModel>();
        services.AddTransient<DashboardViewModel>();
        services.AddTransient<PatientListViewModel>();
        services.AddTransient<PatientFormViewModel>();
        services.AddTransient<PatientProfileViewModel>();
        services.AddTransient<DoctorListViewModel>();
        services.AddTransient<DoctorFormViewModel>();
        services.AddTransient<AppointmentCalendarViewModel>();
        services.AddTransient<AppointmentFormViewModel>();
        services.AddTransient<TokenViewModel>();
        services.AddTransient<ConsultationViewModel>();
        services.AddTransient<InvoiceViewModel>();
        services.AddTransient<ReportsViewModel>();
        services.AddTransient<SaleSummaryViewModel>();
        services.AddTransient<SettingsViewModel>();
        services.AddTransient<InventoryViewModel>();

        // Windows
        services.AddSingleton<MainWindow>();
    }
}
