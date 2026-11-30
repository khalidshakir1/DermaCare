using System;
using DermaCare.Avalonia.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace DermaCare.Avalonia.Helpers;

public interface INavigationService
{
    ViewModelBase? CurrentView { get; }
    event Action? CurrentViewChanged;
    void NavigateTo<TViewModel>(Action<TViewModel>? initialize = null) where TViewModel : ViewModelBase;
}

public class NavigationService : INavigationService
{
    private readonly IServiceProvider _serviceProvider;
    private IServiceScope? _currentScope;
    private ViewModelBase? _currentView;

    public NavigationService(IServiceProvider serviceProvider) => _serviceProvider = serviceProvider;

    public ViewModelBase? CurrentView
    {
        get => _currentView;
        private set
        {
            _currentView = value;
            CurrentViewChanged?.Invoke();
        }
    }

    public event Action? CurrentViewChanged;

    public void NavigateTo<TViewModel>(Action<TViewModel>? initialize = null) where TViewModel : ViewModelBase
    {
        var oldScope = _currentScope;
        var newScope = _serviceProvider.CreateScope();
        _currentScope = newScope;

        var vm = newScope.ServiceProvider.GetRequiredService<TViewModel>();
        initialize?.Invoke(vm);
        CurrentView = vm;

        oldScope?.Dispose();
    }
}
