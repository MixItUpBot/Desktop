using MaterialDesignThemes.Wpf;
using MixItUp.Base.Services;
using MixItUp.Base.Util;
using MixItUp.WPF.Branding;
using MixItUp.WPF.Util;
using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;

namespace MixItUp.WPF.Controls.Dialogs
{
    public partial class UpdateHighlightsDialogControl : UserControl
    {
        internal sealed record Result(bool DontShowAgain, bool OpenChangelog);

        private readonly UpdateHighlightsDeck deck;
        private int index;

        private int PageCount => this.deck.Cards.Count + 1;
        private bool IsFinalPage => this.index == this.deck.Cards.Count;

        internal UpdateHighlightsDialogControl(UpdateHighlightsDeck deck, double availableWidth, double availableHeight)
        {
            this.deck = deck;
            this.InitializeComponent();
            this.Width = Math.Clamp(availableWidth - 32, 0, 680);
            this.HighlightScroll.MaxHeight = Math.Clamp(availableHeight - 216, 70, 300);
            this.VersionText.Text = string.Format(Base.Resources.UpdateHighlightsVersion, deck.Version);
            this.ImageFrame.SetResourceReference(Border.BorderBrushProperty, Brands.IsDarkTheme ? "MIU.Brush.Dark.OutlineVariant" : "MIU.Brush.Light.OutlineVariant");
            this.ShowHighlight();
            _ = this.LoadPatreonCredit();
        }

        internal void FocusCarousel()
        {
            _ = this.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input,
                new Action(() => Keyboard.Focus(this.PrimaryButton)));
        }

        private async Task LoadPatreonCredit()
        {
            try
            {
                // This is the same session-cached random member used by the login screen.
                var member = await ServiceManager.Get<MixItUpService>().GetRandomPatreonMemberShoutout();
                if (member == null || string.IsNullOrWhiteSpace(member.DisplayName)) { return; }

                this.HeaderMemberName.Text = this.FinalMemberName.Text = member.DisplayName;
                this.FinalPatreonCredit.Visibility = Visibility.Visible;
                this.UpdatePatreonHeader();
                if (!string.IsNullOrWhiteSpace(member.AvatarUrl))
                {
                    ImageHelper.SetImageSource(this.HeaderMemberAvatar, member.AvatarUrl, 36, 36, member.DisplayName);
                    ImageHelper.SetImageSource(this.FinalMemberAvatar, member.AvatarUrl, 36, 36, member.DisplayName);
                    this.HeaderMemberAvatar.Visibility = this.FinalMemberAvatar.Visibility = Visibility.Visible;
                }
            }
            catch (Exception ex) { Logger.Log(ex); }
        }

        private void UpdatePatreonHeader()
        {
            this.HeaderPatreon.Visibility = !this.IsFinalPage && !string.IsNullOrWhiteSpace(this.HeaderMemberName.Text)
                ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ShowHighlight()
        {
            this.UpdatePatreonHeader();
            this.CardContent.Visibility = this.IsFinalPage ? Visibility.Collapsed : Visibility.Visible;
            this.PatreonContent.Visibility = this.IsFinalPage ? Visibility.Visible : Visibility.Collapsed;

            if (!this.IsFinalPage)
            {
                var highlight = this.deck.Cards[this.index];
                this.HighlightTitle.Text = highlight.Title;
                this.HighlightBody.Text = highlight.Description;
                this.HighlightImage.ImageSource = highlight.Image;
            }
            this.PrimaryButton.Content = this.IsFinalPage ? Base.Resources.UpdateHighlightsFinish : Base.Resources.Next;
            if (this.index == 0 && this.PreviousButton.IsKeyboardFocusWithin)
            {
                Keyboard.Focus(this.PrimaryButton);
            }
            this.PreviousButton.Visibility = this.index == 0 ? Visibility.Collapsed : Visibility.Visible;
            this.PositionText.Text = string.Format(Base.Resources.UpdateHighlightsPosition, this.index + 1, this.PageCount);
            this.HighlightScroll.ScrollToTop();
            var title = this.IsFinalPage ? this.SupportTitle : this.HighlightTitle;
            UIElementAutomationPeer.FromElement(title)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }

        private void Move(int direction)
        {
            int next = this.index + direction;
            if (next < 0 || next >= this.PageCount) { return; }
            this.index = next;
            this.ShowHighlight();
        }

        private void Previous_Click(object sender, RoutedEventArgs e) { this.Move(-1); }

        private void Primary_Click(object sender, RoutedEventArgs e)
        {
            if (this.IsFinalPage) { this.Dismiss(); }
            else { this.Move(1); }
        }

        private void Patreon_Click(object sender, RoutedEventArgs e)
        {
            ServiceManager.Get<IProcessService>().LaunchLink("https://mixitup.bot/patreon");
        }

        private void Changelog_Click(object sender, RoutedEventArgs e) { this.Dismiss(openChangelog: true); }

        private void Dismiss(bool openChangelog = false)
        {
            DialogHost.CloseDialogCommand.Execute(new Result(this.DontShowAgain.IsChecked == true, openChangelog), this);
        }

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            switch (e.Key)
            {
                case Key.Left: this.Move(-1); break;
                case Key.Right: this.Move(1); break;
                case Key.Escape: this.Dismiss(); break;
                default: return;
            }
            e.Handled = true;
        }
    }
}
