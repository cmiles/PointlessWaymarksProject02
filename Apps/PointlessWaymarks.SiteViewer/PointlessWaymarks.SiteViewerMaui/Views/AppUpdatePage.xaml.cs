#nullable enable
using System;
using Microsoft.Maui.Controls;
using PointlessWaymarks.SiteViewerMaui.Services;
using PointlessWaymarks.SiteViewerMaui.ViewModels;

namespace PointlessWaymarks.SiteViewerMaui.Views;

public partial class AppUpdatePage : ContentPage
{
    private readonly AppUpdateViewModel _viewModel;

    public AppUpdatePage() : this(ServiceHelper.GetService<AppUpdateViewModel>())
    {
    }

    public AppUpdatePage(AppUpdateViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _viewModel.UpdateCanRequestInstalls();
        await _viewModel.CheckForUpdatesAsync(silent: false);
    }
}
