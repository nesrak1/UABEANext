using System.Threading.Tasks;
using UABEANext4.Interfaces;

namespace UABEANext4.Logic.Dialogs;

public interface IDialogService
{
    Task ShowDialog(IDialogAware viewModel);

    void Show(IDialogAware viewModel);

    void Show<TResult>(IDialogAware<TResult> viewModel);

    Task<TResult?> ShowDialog<TResult>(IDialogAware<TResult> viewModel);
}
