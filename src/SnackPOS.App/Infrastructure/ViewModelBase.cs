using CommunityToolkit.Mvvm.ComponentModel;
using SnackPOS.App.ViewModels;
using SnackPOS.Core;

namespace SnackPOS.App.Infrastructure;

public abstract class ViewModelBase(ShopContext ctx, ShellViewModel shell) : ObservableObject
{
    protected ShopContext Ctx { get; } = ctx;
    protected ShellViewModel Shell { get; } = shell;

    protected string Money(long minor) => Ctx.Money.Format(minor);

    /// <summary>
    /// Runs an action and turns any problem into a plain message on screen. Returns false if it failed.
    /// UserFacingException messages are shown as-is; anything else is logged and shown as a generic message.
    /// </summary>
    protected bool Try(Action action, string? whatFailed = null)
    {
        try
        {
            action();
            return true;
        }
        catch (UserFacingException ex)
        {
            Shell.ShowMessage(ex.Message);
            return false;
        }
        catch (Exception ex)
        {
            Ctx.Log.Error(whatFailed ?? "Unexpected error", ex);
            Shell.ShowMessage((whatFailed is null ? "Something went wrong." : $"Couldn't {whatFailed}.") + " Please try again.");
            return false;
        }
    }
}

/// <summary>A full screen (sell, stock, settings, …).</summary>
public abstract class PageViewModel(ShopContext ctx, ShellViewModel shell) : ViewModelBase(ctx, shell)
{
    public abstract string Title { get; }

    /// <summary>Called every time the page is shown.</summary>
    public virtual void OnShown() { }
}
