using MixItUp.Base.Util;
using MixItUp.Base.ViewModel.Actions;
using System.Runtime.InteropServices;
using System.Windows;

namespace MixItUp.WPF.Controls.Actions
{
    public partial class StreamfogActionEditorControl : ActionEditorControlBase
    {
        public StreamfogActionEditorControl() { this.InitializeComponent(); }

        private async void Paste_Click(object sender, RoutedEventArgs e)
        {
            if (this.DataContext is StreamfogActionEditorControlViewModel editor)
            {
                Result result;
                try { result = editor.ImportPayload(Clipboard.GetText()); }
                catch (ExternalException ex) { result = new Result(ex); }
                if (!result.Success) { await DialogHelper.ShowFailedResult(result); }
            }
        }
    }
}
