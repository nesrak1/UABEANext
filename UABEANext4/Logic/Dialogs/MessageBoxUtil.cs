using System.Linq;
using System.Threading.Tasks;
using UABEANext4.ViewModels.Dialogs;

namespace UABEANext4.Logic.Dialogs;

public static class DialogServiceExtensions
{
    public static async Task<MessageBoxResult> ShowMessageBox(
        this IDialogService dialogSvc, string header, string message)
    {
        var messageBoxVm = new MessageBoxViewModel(header, message, MessageBoxType.OK);
        return await dialogSvc.ShowDialog(messageBoxVm) ?? MessageBoxResult.Unknown;
    }

    public static async Task<MessageBoxResult> ShowMessageBox(
        this IDialogService dialogSvc, string header, string message, MessageBoxType buttons)
    {
        var messageBoxVm = new MessageBoxViewModel(header, message, buttons);
        return await dialogSvc.ShowDialog(messageBoxVm) ?? MessageBoxResult.Unknown;
    }

    public static async Task<string> ShowMessageBoxCustom(
        this IDialogService dialogSvc, string header, string message, params string[] buttons)
    {
        var messageBoxVm = new MessageBoxViewModel(header, message, MessageBoxType.Custom, buttons.ToList());
        var res = await dialogSvc.ShowDialog(messageBoxVm) ?? MessageBoxResult.Unknown;
        return res switch
        {
            MessageBoxResult.CustomButtonA => buttons[0],
            MessageBoxResult.CustomButtonB => buttons[1],
            MessageBoxResult.CustomButtonC => buttons[2],
            _ => string.Empty,
        };
    }
}
