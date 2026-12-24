using MixItUp.Base.Model.Settings;
using MixItUp.Base.Model.User;
using MixItUp.Base.Services;
using MixItUp.Base.Util;
using MixItUp.Base.ViewModel.Settings.Generic;
using MixItUp.Base.ViewModels;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace MixItUp.Base.ViewModel.Settings
{
    public class ChatSettingsControlViewModel : UIViewModelBase
    {
        public GenericToggleSettingsOptionControlViewModel SaveChatEventLogs { get; set; }
        public GenericToggleSettingsOptionControlViewModel AddSeparatorsBetweenMessages { get; set; }
        public GenericToggleSettingsOptionControlViewModel UseAlternatingBackgroundColors { get; set; }
        public GenericComboBoxSettingsOptionControlViewModel<ChatEmoteAnimationEnum> EmoteAnimation { get; set; }

        public GenericToggleSettingsOptionControlViewModel ShowLatestChatMessagesAtTop { get; set; }
        public GenericNumberSettingsOptionControlViewModel ChatScrollbackLimit { get; }
        public GenericToggleSettingsOptionControlViewModel ShowMessageTimestamp { get; set; }
        public GenericToggleSettingsOptionControlViewModel TrackWhisperNumbers { get; set; }

        public GenericToggleSettingsOptionControlViewModel HideViewerChatterCount { get; set; }
        public GenericToggleSettingsOptionControlViewModel HideChatUserList { get; set; }
        public GenericToggleSettingsOptionControlViewModel HideDeletedMessages { get; set; }
        public GenericToggleSettingsOptionControlViewModel HideBotMessages { get; set; }
        public GenericToggleSettingsOptionControlViewModel HideWhisperMessages { get; set; }

        public GenericToggleSettingsOptionControlViewModel ShowAlejoPronouns { get; set; }
        public GenericToggleSettingsOptionControlViewModel ShowBetterTTVEmotes { get; set; }
        public GenericToggleSettingsOptionControlViewModel ShowFrankerFaceZEmotes { get; set; }

        public GenericToggleSettingsOptionControlViewModel HideUserAvatar { get; set; }
        public GenericToggleSettingsOptionControlViewModel HideUserRoleBadge { get; set; }
        public GenericToggleSettingsOptionControlViewModel HideUserSubscriberBadge { get; set; }
        public GenericToggleSettingsOptionControlViewModel HideUserSpecialtyBadge { get; set; }
        public GenericTextSettingsOptionControlViewModel HideSpecificUserMessages { get; set; }

        public GenericToggleSettingsOptionControlViewModel UseCustomUsernameColors { get; set; }
        public ObservableCollection<GenericColorComboBoxSettingsOptionControlViewModel> CustomUsernameColorsList { get; set; } = new ObservableCollection<GenericColorComboBoxSettingsOptionControlViewModel>();

        public ChatSettingsControlViewModel()
        {
            this.SaveChatEventLogs = new GenericToggleSettingsOptionControlViewModel(MixItUp.Base.Resources.SaveChatEventLogs, ChannelSession.Settings.SaveChatEventLogs,
                (value) => { ChannelSession.Settings.SaveChatEventLogs = value; });
            this.AddSeparatorsBetweenMessages = new GenericToggleSettingsOptionControlViewModel(MixItUp.Base.Resources.AddSeparatorsBetweenMessages, ChannelSession.Settings.AddSeparatorsBetweenMessages,
                (value) =>
                {
                    ChannelSession.Settings.AddSeparatorsBetweenMessages = value;
                    ChatService.ChatVisualSettingsChanged();
                });
            this.UseAlternatingBackgroundColors = new GenericToggleSettingsOptionControlViewModel(MixItUp.Base.Resources.UseAlternatingBackgroundColors, ChannelSession.Settings.UseAlternatingBackgroundColors,
                (value) =>
                {
                    ChannelSession.Settings.UseAlternatingBackgroundColors = value;
                    ChatService.ChatVisualSettingsChanged();
                });
            this.EmoteAnimation = new GenericComboBoxSettingsOptionControlViewModel<ChatEmoteAnimationEnum>(MixItUp.Base.Resources.EmoteAnimation,
                new List<ChatEmoteAnimationEnum>() { ChatEmoteAnimationEnum.None, ChatEmoteAnimationEnum.Short, ChatEmoteAnimationEnum.Loop },
                ChannelSession.Settings.ChatEmoteAnimation,
                (value) =>
                {
                    ChannelSession.Settings.ChatEmoteAnimation = value;
                    ChatService.ChatVisualSettingsChanged();
                });

            this.ShowLatestChatMessagesAtTop = new GenericToggleSettingsOptionControlViewModel(MixItUp.Base.Resources.ShowLatestChatMessagesAtTopInsteadOfBottom, ChannelSession.Settings.LatestChatAtTop,
                (value) =>
                {
                    if (ChannelSession.Settings.LatestChatAtTop != value)
                    {
                        ChannelSession.Settings.LatestChatAtTop = value;
                        var messages = ServiceManager.Get<ChatService>().Messages;
                        messages.ClearAndAddRange(messages.Reverse().ToList());
                        var alerts = ServiceManager.Get<AlertsService>().Alerts;
                        alerts.ClearAndAddRange(alerts.Reverse().ToList());
                    }
                });
            this.ChatScrollbackLimit = new GenericNumberSettingsOptionControlViewModel(Resources.ChatScrollbackLimit,
                ChannelSession.Settings.ChatScrollbackLimit, value =>
                {
                    ChannelSession.Settings.ChatScrollbackLimit = value;
                    ServiceManager.Get<ChatService>().TrimScrollback();
                }, string.Format(Resources.ChatScrollbackRange, SettingsV3Model.MinimumChatScrollback, SettingsV3Model.MaximumChatScrollback))
            {
                Minimum = SettingsV3Model.MinimumChatScrollback,
                Maximum = SettingsV3Model.MaximumChatScrollback,
                ValueWidth = 70
            };
            this.ShowMessageTimestamp = new GenericToggleSettingsOptionControlViewModel(MixItUp.Base.Resources.ShowMessageTimestamp, ChannelSession.Settings.ShowChatMessageTimestamps,
                (value) => { ChannelSession.Settings.ShowChatMessageTimestamps = value; });
            this.TrackWhisperNumbers = new GenericToggleSettingsOptionControlViewModel(MixItUp.Base.Resources.TrackWhispererNumbers, ChannelSession.Settings.TrackWhispererNumber,
                (value) => { ChannelSession.Settings.TrackWhispererNumber = value; });

            this.HideViewerChatterCount = new GenericToggleSettingsOptionControlViewModel(MixItUp.Base.Resources.HideViewerAndChatterNumbers, ChannelSession.Settings.HideViewerAndChatterNumbers,
                (value) => { ChannelSession.Settings.HideViewerAndChatterNumbers = value; });
            this.HideChatUserList = new GenericToggleSettingsOptionControlViewModel(MixItUp.Base.Resources.HideChatUserList, ChannelSession.Settings.HideChatUserList,
                (value) => { ChannelSession.Settings.HideChatUserList = value; });
            this.HideDeletedMessages = new GenericToggleSettingsOptionControlViewModel(MixItUp.Base.Resources.HideDeletedMessages, ChannelSession.Settings.HideDeletedMessages,
                (value) => { ChannelSession.Settings.HideDeletedMessages = value; });
            this.HideBotMessages = new GenericToggleSettingsOptionControlViewModel(MixItUp.Base.Resources.HideBotMessages, ChannelSession.Settings.HideBotMessages,
                (value) => { ChannelSession.Settings.HideBotMessages = value; });
            this.HideWhisperMessages = new GenericToggleSettingsOptionControlViewModel(MixItUp.Base.Resources.HideWhisperMessages, ChannelSession.Settings.HideWhisperMessages,
                (value) => { ChannelSession.Settings.HideWhisperMessages = value; });

            this.ShowAlejoPronouns = new GenericToggleSettingsOptionControlViewModel(MixItUp.Base.Resources.ShowAlejoPronouns, ChannelSession.Settings.ShowAlejoPronouns,
                (value) => { ChannelSession.Settings.ShowAlejoPronouns = value; });
            this.ShowBetterTTVEmotes = new GenericToggleSettingsOptionControlViewModel(MixItUp.Base.Resources.ShowBetterTTVEmotes, ChannelSession.Settings.ShowBetterTTVEmotes,
                (value) => { ChannelSession.Settings.ShowBetterTTVEmotes = value; });
            this.ShowFrankerFaceZEmotes = new GenericToggleSettingsOptionControlViewModel(MixItUp.Base.Resources.ShowFrankerFaceZEmotes, ChannelSession.Settings.ShowFrankerFaceZEmotes,
                (value) => { ChannelSession.Settings.ShowFrankerFaceZEmotes = value; });

            this.HideUserAvatar = new GenericToggleSettingsOptionControlViewModel(MixItUp.Base.Resources.HideUserAvatar, ChannelSession.Settings.HideUserAvatar,
                (value) =>
                {
                    ChannelSession.Settings.HideUserAvatar = value;
                    ChatService.ChatVisualSettingsChanged();
                });
            this.HideUserRoleBadge = new GenericToggleSettingsOptionControlViewModel(MixItUp.Base.Resources.HideUserRoleBadge, ChannelSession.Settings.HideUserRoleBadge,
                (value) =>
                {
                    ChannelSession.Settings.HideUserRoleBadge = value;
                    ChatService.ChatVisualSettingsChanged();
                });
            this.HideUserSubscriberBadge = new GenericToggleSettingsOptionControlViewModel(MixItUp.Base.Resources.HideUserSubscriberBadge, ChannelSession.Settings.HideUserSubscriberBadge,
                (value) =>
                {
                    ChannelSession.Settings.HideUserSubscriberBadge = value;
                    ChatService.ChatVisualSettingsChanged();
                });
            this.HideUserSpecialtyBadge = new GenericToggleSettingsOptionControlViewModel(MixItUp.Base.Resources.HideUserSpecialtyBadge, ChannelSession.Settings.HideUserSpecialtyBadge,
                (value) =>
                {
                    ChannelSession.Settings.HideUserSpecialtyBadge = value;
                    ChatService.ChatVisualSettingsChanged();
                });
            this.HideSpecificUserMessages = new GenericTextSettingsOptionControlViewModel(MixItUp.Base.Resources.HideSpecificUserMessagesSpaceSeparated, string.Join(" ", ChannelSession.Settings.HideSpecificUserMessages),
                (value) =>
                {
                    ChannelSession.Settings.HideSpecificUserMessages.Clear();
                    if (!string.IsNullOrWhiteSpace(value))
                    {
                        string[] splits = value.Split(' ');
                        if (splits != null)
                        {
                            foreach (string split in splits)
                            {
                                ChannelSession.Settings.HideSpecificUserMessages.Add(split.ToLower());
                            }
                        }
                    }
                },
                allowEmpty: true);

            this.UseCustomUsernameColors = new GenericToggleSettingsOptionControlViewModel(MixItUp.Base.Resources.UseCustomUsernameColors, ChannelSession.Settings.UseCustomUsernameColors,
                (value) =>
                {
                    ChannelSession.Settings.UseCustomUsernameColors = value;
                    this.EnableDisableUsernameColors();
                    ChatService.ChatVisualSettingsChanged();
                });

            foreach (UserRoleEnum role in UserRoles.All.OrderBy(r => r))
            {
                string name = EnumHelper.GetEnumName(role);
                name = MixItUp.Base.Resources.ResourceManager.GetSafeString(name);
                this.CustomUsernameColorsList.Add(new GenericColorComboBoxSettingsOptionControlViewModel(name,
                    ChannelSession.Settings.CustomUsernameRoleColors.ContainsKey(role) ? ChannelSession.Settings.CustomUsernameRoleColors[role] : null,
                    (value) =>
                    {
                        if (!string.IsNullOrEmpty(value) && !value.Equals(GenericColorComboBoxSettingsOptionControlViewModel.NoneOption))
                        {
                            ChannelSession.Settings.CustomUsernameRoleColors[role] = value;
                        }
                        else
                        {
                            ChannelSession.Settings.CustomUsernameRoleColors.Remove(role);
                        }
                        ChatService.ChatVisualSettingsChanged();
                    }));
            }

            foreach (GenericColorComboBoxSettingsOptionControlViewModel colorOption in this.CustomUsernameColorsList)
            {
                colorOption.RemoveTransparent();
                colorOption.AddNoneOption();
            }

            this.EnableDisableUsernameColors();
        }

        private void EnableDisableUsernameColors()
        {
            foreach (GenericColorComboBoxSettingsOptionControlViewModel colorOption in this.CustomUsernameColorsList)
            {
                colorOption.Enabled = ChannelSession.Settings.UseCustomUsernameColors;
            }
        }
    }
}
