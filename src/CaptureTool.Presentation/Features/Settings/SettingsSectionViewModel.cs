using CaptureTool.Presentation.ViewModels;

namespace CaptureTool.Presentation.Features.Settings;

/// <summary>Refreshes committed settings without treating binding updates as user edits.</summary>
public abstract class SettingsSectionViewModel : ViewModelBase
{
    public bool IsRefreshing { get; private set; }

    public void Refresh()
    {
        IsRefreshing = true;
        try
        {
            RefreshCore();
        }
        finally
        {
            IsRefreshing = false;
        }
    }

    protected abstract void RefreshCore();
}
