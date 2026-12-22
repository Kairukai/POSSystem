using System.Windows.Controls;
using System.Windows.Documents;
using CommunityToolkit.Mvvm.Input;
using SnackPOS.App.Infrastructure;
using SnackPOS.App.Infrastructure.Printing;

namespace SnackPOS.App.ViewModels;

/// <summary>Shows a report as it will look on paper, with one big Print button (Windows print dialog).</summary>
/// <param name="returnTo">The page "Back" returns to (the one that opened the preview).</param>
public sealed partial class PrintPreviewViewModel(ShopContext ctx, ShellViewModel shell, PrintableReport report, PageViewModel returnTo)
    : PageViewModel(ctx, shell)
{
    public IRelayCommand BackCommand => new RelayCommand(() => Shell.Navigate(returnTo));

    /// <summary>Preview width: A4 at 96 dpi.</summary>
    public const double PreviewWidth = 794;

    public override string Title => $"Print: {report.Title}";

    public FlowDocument? Document { get; private set; }

    public override void OnShown()
    {
        Try(() => Document = report.Build(PreviewWidth), "prepare the report");
        OnPropertyChanged(nameof(Document));
    }

    [RelayCommand]
    private void Print()
    {
        var dialog = new PrintDialog();
        if (dialog.ShowDialog() != true) return;
        if (Try(() =>
            {
                // Lay the report out again for the chosen printer's paper (A4, Letter or a narrow receipt roll).
                var doc = report.Build(dialog.PrintableAreaWidth);
                doc.PageHeight = dialog.PrintableAreaHeight;
                dialog.PrintDocument(((IDocumentPaginatorSource)doc).DocumentPaginator, $"SnackPOS – {report.Title}");
            }, "print. Check that the printer is on and has paper, then try again"))
            Shell.ShowToast("Sent to the printer.");
    }
}
