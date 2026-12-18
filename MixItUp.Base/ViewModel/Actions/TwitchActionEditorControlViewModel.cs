using MixItUp.Base.Model.Actions;
using MixItUp.Base.Model.Twitch.ChannelPoints;
using MixItUp.Base.Services;
using MixItUp.Base.Services.Twitch;
using MixItUp.Base.Services.Twitch.New;
using MixItUp.Base.Util;
using MixItUp.Base.ViewModel.Twitch;
using MixItUp.Base.ViewModels;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;

namespace MixItUp.Base.ViewModel.Actions
{
    public class TwitchPredictionOutcomeViewModel : UIViewModelBase
    {
        public string Outcome
        {
            get { return this.outcome; }
            set
            {
                this.outcome = value;
                this.NotifyPropertyChanged();
            }
        }
        private string outcome;

        public ICommand DeleteCommand { get; private set; }

        private TwitchActionEditorControlViewModel viewModel;

        public TwitchPredictionOutcomeViewModel(TwitchActionEditorControlViewModel viewModel, string outcome = null)
        {
            this.viewModel = viewModel;
            this.Outcome = outcome;
            this.DeleteCommand = this.CreateCommand(() =>
            {
                this.viewModel.RemovePredictionOutcome(this);
            });
        }
    }

    public class TwitchActionEditorControlViewModel : GroupActionEditorControlViewModel
    {
        private const int PredictionMinimumOutcomes = 2;
        private const int PredictionMaximumOutcomes = 10;
        private const int PredictionOutcomeMaxLength = 25;
        private const int PredictionTitleMaxLength = 45;

        public override ActionTypeEnum Type { get { return ActionTypeEnum.Twitch; } }

        public IEnumerable<TwitchActionType> ActionTypes { get { return EnumHelper.GetEnumList<TwitchActionType>(); } }

        public TwitchActionType SelectedActionType
        {
            get { return this.selectedActionType; }
            set
            {
                this.selectedActionType = value;
                this.NotifyPropertyChanged();
                this.NotifyPropertyChanged(nameof(this.ShowUsernameGrid));
                this.NotifyPropertyChanged(nameof(this.ShowTextGrid));
                this.NotifyPropertyChanged(nameof(this.ShowSetCustomTagsGrid));
                this.NotifyPropertyChanged(nameof(this.ShowAdGrid));
                this.NotifyPropertyChanged(nameof(this.ShowClipsGrid));
                this.NotifyPropertyChanged(nameof(this.ShowStreamMarkerGrid));
                this.NotifyPropertyChanged(nameof(this.ShowUpdateChannelPointRewardGrid));
                this.NotifyPropertyChanged(nameof(this.ShowPollGrid));
                this.NotifyPropertyChanged(nameof(this.ShowPredictionGrid));
                this.NotifyPropertyChanged(nameof(this.ShowSubActions));
                this.NotifyPropertyChanged(nameof(this.ShowSendAnnouncementGrid));
                this.NotifyPropertyChanged(nameof(this.ShowSetContentClassificationLabelsGrid));
                this.NotifyPropertyChanged(nameof(this.ShowSetChatSettingsGrid));
                this.NotifyPropertyChanged(nameof(this.ShowVIPUserSettingsGrid));
                this.NotifyPropertyChanged(nameof(this.ShowWarnUserGrid));
                this.NotifyPropertyChanged(nameof(this.ShowPinMessageGrid));
                this.NotifyPropertyChanged(nameof(this.ShowSetSuspiciousUserStatusGrid));
                this.NotifyPropertyChanged(nameof(this.ShowBlockUserGrid));
                this.NotifyPropertyChanged(nameof(this.ShowUpdateRedemptionStatusGrid));
            }
        }
        private TwitchActionType selectedActionType;

        public bool ShowSubActions { get { return this.SelectedActionType == TwitchActionType.CreatePoll || this.SelectedActionType == TwitchActionType.CreatePrediction; } }

        public bool ShowInfoInChat
        {
            get { return this.showInfoInChat; }
            set
            {
                this.showInfoInChat = value;
                this.NotifyPropertyChanged();
            }
        }
        private bool showInfoInChat;

        public bool ShowUsernameGrid
        {
            get
            {
                return this.SelectedActionType == TwitchActionType.Raid ||
                    this.SelectedActionType == TwitchActionType.UnVIPUser ||
                    this.SelectedActionType == TwitchActionType.SendShoutout ||
                    this.SelectedActionType == TwitchActionType.SetSuspiciousUserStatus ||
                    this.SelectedActionType == TwitchActionType.RemoveSuspiciousUserStatus ||
                    this.SelectedActionType == TwitchActionType.BlockUser ||
                    this.SelectedActionType == TwitchActionType.UnblockUser;
            }
        }

        public string Username
        {
            get { return this.username; }
            set
            {
                this.username = value;
                this.NotifyPropertyChanged();
            }
        }
        private string username;

        public bool ShowTextGrid { get { return this.SelectedActionType == TwitchActionType.SetTitle || this.SelectedActionType == TwitchActionType.SetGame; } }

        public string Text
        {
            get { return this.text; }
            set
            {
                this.text = value;
                this.NotifyPropertyChanged();
            }
        }
        private string text;

        public bool ShowSetCustomTagsGrid { get { return this.SelectedActionType == TwitchActionType.SetCustomTags; } }

        public TwitchTagEditorViewModel TagEditor { get; set; } = new TwitchTagEditorViewModel();

        public bool ShowAdGrid { get { return this.SelectedActionType == TwitchActionType.RunAd; } }

        public IEnumerable<int> AdLengths { get { return TwitchActionModel.SupportedAdLengths; } }

        public int SelectedAdLength
        {
            get { return this.selectedAdLength; }
            set
            {
                this.selectedAdLength = value;
                this.NotifyPropertyChanged();
            }
        }
        private int selectedAdLength = TwitchActionModel.SupportedAdLengths.FirstOrDefault();

        public bool ShowClipsGrid { get { return this.SelectedActionType == TwitchActionType.Clip; } }



        public string ClipTitle
        {
            get { return this.clipTitle; }
            set
            {
                this.clipTitle = value;
                this.NotifyPropertyChanged();
            }
        }
        private string clipTitle;

        public string ClipDuration
        {
            get { return (this.clipDuration.HasValue) ? this.clipDuration.ToString() : string.Empty; }
            set
            {
                if (float.TryParse(value, out float duration))
                {
                    this.clipDuration = duration;
                }
                else
                {
                    this.clipDuration = null;
                }
                this.NotifyPropertyChanged();
            }
        }
        private float? clipDuration;

        public bool ShowStreamMarkerGrid { get { return this.SelectedActionType == TwitchActionType.StreamMarker; } }

        public string StreamMarkerDescription
        {
            get { return this.streamMarkerDescription; }
            set
            {
                this.streamMarkerDescription = value;
                this.NotifyPropertyChanged();
            }
        }
        private string streamMarkerDescription;

        public bool ShowUpdateChannelPointRewardGrid { get { return this.SelectedActionType == TwitchActionType.UpdateChannelPointReward; } }

        public ObservableCollection<CustomChannelPointRewardModel> ChannelPointRewards { get; set; } = new ObservableCollection<CustomChannelPointRewardModel>();

        public CustomChannelPointRewardModel ChannelPointReward
        {
            get { return this.channelPointReward; }
            set
            {
                this.channelPointReward = value;
                this.NotifyPropertyChanged();
                this.NotifyPropertyChanged(nameof(RewardAvailabilityMessage));
                if (value == null) { return; }

                if (this.existingChannelPointRewardID == Guid.Empty)
                {
                    this.ChannelPointRewardState = this.ChannelPointReward.is_enabled;
                    this.ChannelPointRewardPaused = this.ChannelPointReward.is_paused;
                    this.ChannelPointRewardName = this.ChannelPointReward.title;
                    this.ChannelPointRewardDescription = this.ChannelPointReward.prompt;
                    this.ChannelPointRewardBackgroundColor = this.ChannelPointReward.background_color;
                    this.ChannelPointRewardCost = this.ChannelPointReward.cost.ToString();
                    this.ChannelPointRewardMaxPerStream = this.ChannelPointReward.max_per_stream_setting.max_per_stream.ToString();
                    this.ChannelPointRewardMaxPerUser = this.ChannelPointReward.max_per_user_per_stream_setting.max_per_user_per_stream.ToString();
                    this.ChannelPointRewardGlobalCooldown = (this.ChannelPointReward.global_cooldown_setting.global_cooldown_seconds / 60).ToString();
                    this.ChannelPointRewardUpdateCooldownsAndLimits = (this.ChannelPointReward.max_per_stream_setting.is_enabled || this.ChannelPointReward.max_per_user_per_stream_setting.is_enabled || this.ChannelPointReward.global_cooldown_setting.is_enabled);
                }
                this.existingChannelPointRewardID = Guid.Empty;
            }
        }
        private CustomChannelPointRewardModel channelPointReward;

        public bool ChannelPointRewardState
        {
            get { return this.channelPointRewardState; }
            set
            {
                this.channelPointRewardState = value;
                this.NotifyPropertyChanged();
            }
        }
        private bool channelPointRewardState;

        public bool ChannelPointRewardPaused
        {
            get { return this.channelPointRewardPaused; }
            set
            {
                this.channelPointRewardPaused = value;
                this.NotifyPropertyChanged();
            }
        }
        private bool channelPointRewardPaused;

        public string ChannelPointRewardName
        {
            get { return this.channelPointRewardName; }
            set
            {
                this.channelPointRewardName = value;
                this.NotifyPropertyChanged();
            }
        }
        private string channelPointRewardName;

        public string ChannelPointRewardDescription
        {
            get { return this.channelPointRewardDescription; }
            set
            {
                this.channelPointRewardDescription = value;
                this.NotifyPropertyChanged();
            }
        }
        private string channelPointRewardDescription;

        public string ChannelPointRewardBackgroundColor
        {
            get { return this.channelPointRewardBackgroundColor; }
            set
            {
                this.channelPointRewardBackgroundColor = value;
                this.NotifyPropertyChanged();
            }
        }
        private string channelPointRewardBackgroundColor;

        public string ChannelPointRewardCost
        {
            get { return this.channelPointRewardCost; }
            set
            {
                this.channelPointRewardCost = value;
                this.NotifyPropertyChanged();
            }
        }
        private string channelPointRewardCost;

        public bool ChannelPointRewardUpdateCooldownsAndLimits
        {
            get { return this.channelPointRewardUpdateCooldownsAndLimits; }
            set
            {
                this.channelPointRewardUpdateCooldownsAndLimits = value;
                this.NotifyPropertyChanged();

                if (!this.ChannelPointRewardUpdateCooldownsAndLimits)
                {
                    this.ChannelPointRewardMaxPerStream = string.Empty;
                    this.ChannelPointRewardMaxPerUser = string.Empty;
                    this.ChannelPointRewardGlobalCooldown = string.Empty;
                }
            }
        }
        private bool channelPointRewardUpdateCooldownsAndLimits = false;

        public string ChannelPointRewardMaxPerStream
        {
            get { return this.channelPointRewardMaxPerStream; }
            set
            {
                this.channelPointRewardMaxPerStream = value;
                this.NotifyPropertyChanged();
            }
        }
        private string channelPointRewardMaxPerStream;

        public string ChannelPointRewardMaxPerUser
        {
            get { return this.channelPointRewardMaxPerUser; }
            set
            {
                this.channelPointRewardMaxPerUser = value;
                this.NotifyPropertyChanged();
            }
        }
        private string channelPointRewardMaxPerUser;

        public string ChannelPointRewardGlobalCooldown
        {
            get { return this.channelPointRewardGlobalCooldown; }
            set
            {
                this.channelPointRewardGlobalCooldown = value;
                this.NotifyPropertyChanged();
            }
        }
        private string channelPointRewardGlobalCooldown;

        private Guid existingChannelPointRewardID;
        private Guid pendingRewardID;
        public string RewardAvailabilityMessage => pendingRewardID != Guid.Empty && ChannelPointReward == null
            ? Resources.TwitchRewardUnavailable : Resources.TwitchActionChannelPointRewardMustBeCreatedInMixItUp;

        public bool ShowPollGrid { get { return this.SelectedActionType == TwitchActionType.CreatePoll; } }

        public string PollTitle
        {
            get { return this.pollTitle; }
            set
            {
                this.pollTitle = value;
                this.NotifyPropertyChanged();
            }
        }
        private string pollTitle;

        public int PollDurationSeconds
        {
            get { return this.pollDurationSeconds; }
            set
            {
                this.pollDurationSeconds = value;
                this.NotifyPropertyChanged();
            }
        }
        private int pollDurationSeconds = 60;

        public string PollChannelPointsCost
        {
            get { return (this.pollChannelPointsCost > 0) ? this.pollChannelPointsCost.ToString() : string.Empty; }
            set
            {
                if (int.TryParse(value, out int cost) && cost > 0)
                {
                    this.pollChannelPointsCost = cost;
                }
                else
                {
                    this.pollChannelPointsCost = 0;
                }
                this.NotifyPropertyChanged();
            }
        }
        private int pollChannelPointsCost = 0;

        public string PollBitsCost
        {
            get { return (this.pollBitsCost > 0) ? this.pollBitsCost.ToString() : string.Empty; }
            set
            {
                if (int.TryParse(value, out int cost) && cost > 0)
                {
                    this.pollBitsCost = cost;
                }
                else
                {
                    this.pollBitsCost = 0;
                }
                this.NotifyPropertyChanged();
            }
        }
        private int pollBitsCost = 0;

        public string PollChoice1
        {
            get { return this.pollChoice1; }
            set
            {
                this.pollChoice1 = value;
                this.NotifyPropertyChanged();
            }
        }
        private string pollChoice1;

        public string PollChoice2
        {
            get { return this.pollChoice2; }
            set
            {
                this.pollChoice2 = value;
                this.NotifyPropertyChanged();
            }
        }
        private string pollChoice2;

        public string PollChoice3
        {
            get { return this.pollChoice3; }
            set
            {
                this.pollChoice3 = value;
                this.NotifyPropertyChanged();
            }
        }
        private string pollChoice3;

        public string PollChoice4
        {
            get { return this.pollChoice4; }
            set
            {
                this.pollChoice4 = value;
                this.NotifyPropertyChanged();
            }
        }
        private string pollChoice4;

        public string PollChoice5
        {
            get { return this.pollChoice5; }
            set
            {
                this.pollChoice5 = value;
                this.NotifyPropertyChanged();
            }
        }
        private string pollChoice5;

        public bool ShowPredictionGrid { get { return this.SelectedActionType == TwitchActionType.CreatePrediction; } }

        public string PredictionTitle
        {
            get { return this.predictionTitle; }
            set
            {
                this.predictionTitle = value;
                this.NotifyPropertyChanged();
            }
        }
        private string predictionTitle;

        public int PredictionDurationSeconds
        {
            get { return this.predictionDurationSeconds; }
            set
            {
                this.predictionDurationSeconds = value;
                this.NotifyPropertyChanged();
            }
        }
        private int predictionDurationSeconds = 60;

        public ObservableCollection<TwitchPredictionOutcomeViewModel> PredictionAdditionalOutcomes { get; } = new ObservableCollection<TwitchPredictionOutcomeViewModel>();

        public ICommand AddPredictionOutcomeCommand { get; private set; }

        public bool CanAddPredictionOutcome { get { return this.TotalPredictionOutcomeCount < PredictionMaximumOutcomes; } }

        public int TotalPredictionOutcomeCount { get { return PredictionMinimumOutcomes + this.PredictionAdditionalOutcomes.Count; } }

        public string PredictionOutcome1
        {
            get { return this.predictionOutcome1; }
            set
            {
                this.predictionOutcome1 = value;
                this.NotifyPropertyChanged();
            }
        }
        private string predictionOutcome1;

        public string PredictionOutcome2
        {
            get { return this.predictionOutcome2; }
            set
            {
                this.predictionOutcome2 = value;
                this.NotifyPropertyChanged();
            }
        }
        private string predictionOutcome2;

        public bool ShowSendAnnouncementGrid { get { return this.SelectedActionType == TwitchActionType.SendChatAnnouncement; } }

        public string TimeLength
        {
            get { return this.timeLength; }
            set
            {
                this.timeLength = value;
                this.NotifyPropertyChanged();
            }
        }
        private string timeLength;

        public string Message
        {
            get { return this.message; }
            set
            {
                this.message = value;
                this.NotifyPropertyChanged();
            }
        }
        private string message;

        public IEnumerable<TwitchAnnouncementColor> AnnouncementColors { get { return EnumHelper.GetEnumList<TwitchAnnouncementColor>(); } }

        public TwitchAnnouncementColor SelectedAnnouncementColor
        {
            get { return this.selectedAnnouncementColor; }
            set
            {
                this.selectedAnnouncementColor = value;
                this.NotifyPropertyChanged();
            }
        }
        private TwitchAnnouncementColor selectedAnnouncementColor = TwitchAnnouncementColor.Primary;

        public bool SendAnnouncementAsStreamer
        {
            get { return this.sendAnnouncementAsStreamer; }
            set
            {
                this.sendAnnouncementAsStreamer = value;
                this.NotifyPropertyChanged();
            }
        }
        private bool sendAnnouncementAsStreamer = true;

        public bool ShowSetContentClassificationLabelsGrid { get { return this.SelectedActionType == TwitchActionType.SetContentClassificationLabels; } }

        public TwitchContentClassificationLabelsEditorViewModel ContentClassificationLabelsEditor { get; set; } = new TwitchContentClassificationLabelsEditorViewModel();

        public bool ShowSetChatSettingsGrid { get { return this.SelectedActionType == TwitchActionType.SetChatSettings; } }

        public bool? ChatSettingsSlowMode
        {
            get { return this.chatSettingsSlowMode; }
            set
            {
                this.chatSettingsSlowMode = value;
                this.NotifyPropertyChanged();
                this.NotifyPropertyChanged(nameof(this.ChatSettingsSlowModeEnabled));
            }
        }
        private bool? chatSettingsSlowMode = null;

        public bool ChatSettingsSlowModeEnabled { get { return this.ChatSettingsSlowMode.GetValueOrDefault(); } }

        public int ChatSettingsSlowModeDuration
        {
            get { return this.chatSettingsSlowModeDuration; }
            set
            {
                this.chatSettingsSlowModeDuration = value;
                this.NotifyPropertyChanged();
            }
        }
        private int chatSettingsSlowModeDuration = 0;

        public bool? ChatSettingsFollowerMode
        {
            get { return this.chatSettingsFollowerMode; }
            set
            {
                this.chatSettingsFollowerMode = value;
                this.NotifyPropertyChanged();
                this.NotifyPropertyChanged(nameof(this.ChatSettingsFollowerModeEnabled));
            }
        }
        private bool? chatSettingsFollowerMode = null;

        public bool ChatSettingsFollowerModeEnabled { get { return this.ChatSettingsFollowerMode.GetValueOrDefault(); } }

        public int ChatSettingsFollowerModeDuration
        {
            get { return this.chatSettingsFollowerModeDuration; }
            set
            {
                this.chatSettingsFollowerModeDuration = value;
                this.NotifyPropertyChanged();
            }
        }
        private int chatSettingsFollowerModeDuration = 0;

        public bool? ChatSettingsSubscriberMode
        {
            get { return this.chatSettingsSubscriberMode; }
            set
            {
                this.chatSettingsSubscriberMode = value;
                this.NotifyPropertyChanged();
            }
        }
        private bool? chatSettingsSubscriberMode = null;

        public bool? ChatSettingsEmoteMode
        {
            get { return this.chatSettingsEmoteMode; }
            set
            {
                this.chatSettingsEmoteMode = value;
                this.NotifyPropertyChanged();
            }
        }
        private bool? chatSettingsEmoteMode = null;

        public bool? ChatSettingsUniqueChatMode
        {
            get { return this.chatSettingsUniqueChatMode; }
            set
            {
                this.chatSettingsUniqueChatMode = value;
                this.NotifyPropertyChanged();
            }
        }
        private bool? chatSettingsUniqueChatMode = null;

        public bool? ChatSettingsNonModeratorChat
        {
            get { return this.chatSettingsNonModeratorChat; }
            set
            {
                this.chatSettingsNonModeratorChat = value;
                this.NotifyPropertyChanged();
                this.NotifyPropertyChanged(nameof(this.ChatSettingsNonModeratorChatEnabled));
            }
        }
        private bool? chatSettingsNonModeratorChat = null;

        public bool ChatSettingsNonModeratorChatEnabled { get { return this.ChatSettingsNonModeratorChat.GetValueOrDefault(); } }

        public List<int> ChatSettingsNonModeratorChatDurations { get; set; } = new List<int>() { 2, 4, 6 };
        public int SelectedChatSettingsNonModeratorChatDuration
        {
            get { return this.selectedChatSettingsNonModeratorChatDuration; }
            set
            {
                this.selectedChatSettingsNonModeratorChatDuration = value;
                this.NotifyPropertyChanged();
            }
        }
        private int selectedChatSettingsNonModeratorChatDuration;

        public bool ShowVIPUserSettingsGrid { get { return this.SelectedActionType == TwitchActionType.VIPUser; } }

        public bool ExtendVIPRemoval { get; set; }

        public int VIPUserAutomaticRemovalAmount
        {
            get { return this.vipUserAutomaticRemovalAmount; }
            set
            {
                this.vipUserAutomaticRemovalAmount = value > 0 ? value : 0;
                this.NotifyPropertyChanged();
            }
        }
        private int vipUserAutomaticRemovalAmount;

        public IEnumerable<DurationSpanTypeEnum> VIPUserAutomaticRemovalDurations { get; set; } = EnumHelper.GetEnumList<DurationSpanTypeEnum>();

        public DurationSpanTypeEnum SelectedVIPUserAutomaticRemovalDuration
        {
            get { return this.selectedVIPUserAutomaticRemovalDuration; }
            set
            {
                this.selectedVIPUserAutomaticRemovalDuration = value;
                this.NotifyPropertyChanged();
            }
        }
        private DurationSpanTypeEnum selectedVIPUserAutomaticRemovalDuration = DurationSpanTypeEnum.Days;

        public bool ShowWarnUserGrid { get { return this.SelectedActionType == TwitchActionType.WarnUser; } }

        public string WarnReason
        {
            get { return this.warnReason; }
            set
            {
                this.warnReason = value;
                this.NotifyPropertyChanged();
            }
        }
        private string warnReason;

        public bool ShowPinMessageGrid { get { return this.SelectedActionType == TwitchActionType.PinMessage; } }

        public string PinMessageText
        {
            get { return this.pinMessageText; }
            set
            {
                this.pinMessageText = value;
                this.NotifyPropertyChanged();
            }
        }
        private string pinMessageText;

        public bool ShowSetSuspiciousUserStatusGrid { get { return this.SelectedActionType == TwitchActionType.SetSuspiciousUserStatus; } }

        public IEnumerable<TwitchSuspiciousUserStatus> SuspiciousUserStatuses { get { return EnumHelper.GetEnumList<TwitchSuspiciousUserStatus>(); } }

        public TwitchSuspiciousUserStatus SelectedSuspiciousUserStatus
        {
            get { return this.selectedSuspiciousUserStatus; }
            set
            {
                this.selectedSuspiciousUserStatus = value;
                this.NotifyPropertyChanged();
            }
        }
        private TwitchSuspiciousUserStatus selectedSuspiciousUserStatus = TwitchSuspiciousUserStatus.ActiveMonitoring;

        public bool ShowBlockUserGrid { get { return this.SelectedActionType == TwitchActionType.BlockUser; } }

        public IEnumerable<TwitchBlockUserReason> BlockUserReasons { get { return EnumHelper.GetEnumList<TwitchBlockUserReason>(); } }

        public bool ShowUpdateRedemptionStatusGrid { get { return this.SelectedActionType == TwitchActionType.UpdateRedemptionStatus; } }

        public IEnumerable<TwitchRedemptionStatusType> RedemptionStatusTypes { get { return EnumHelper.GetEnumList<TwitchRedemptionStatusType>(); } }

        public TwitchRedemptionStatusType SelectedRedemptionStatus
        {
            get { return this.selectedRedemptionStatus; }
            set
            {
                this.selectedRedemptionStatus = value;
                this.NotifyPropertyChanged();
            }
        }
        private TwitchRedemptionStatusType selectedRedemptionStatus = TwitchRedemptionStatusType.Fulfilled;

        public TwitchBlockUserReason SelectedBlockUserReason
        {
            get { return this.selectedBlockUserReason; }
            set
            {
                this.selectedBlockUserReason = value;
                this.NotifyPropertyChanged();
            }
        }
        private TwitchBlockUserReason selectedBlockUserReason = TwitchBlockUserReason.None;

        private IEnumerable<string> existingTags = null;
        private IEnumerable<string> existingContentClassificationLabelIDs = null;

        public TwitchActionEditorControlViewModel(TwitchActionModel action)
            : base(action)
        {
            this.InitializePredictionCommands();
            action.UpdateSetChatSettingsProperties();

            this.SelectedActionType = action.ActionType;

            if (this.ShowUsernameGrid)
            {
                this.Username = action.Username;
                if (this.ShowSetSuspiciousUserStatusGrid)
                {
                    this.SelectedSuspiciousUserStatus = action.SuspiciousUserStatus;
                }
                if (this.ShowBlockUserGrid)
                {
                    this.SelectedBlockUserReason = action.BlockUserReason;
                }
            }
            else if (this.ShowTextGrid)
            {
                this.Text = action.Text;
            }
            else if (this.ShowSetCustomTagsGrid)
            {
                this.existingTags = action.CustomTags;
            }
            else if (this.ShowAdGrid)
            {
                this.SelectedAdLength = action.AdLength;
            }
            else if (this.ShowClipsGrid)
            {
                this.ShowInfoInChat = action.ShowInfoInChat;
                this.ClipTitle = action.ClipTitle;
                this.ClipDuration = (action.ClipDuration.HasValue) ? action.ClipDuration.ToString() : string.Empty;
            }
            else if (this.ShowStreamMarkerGrid)
            {
                this.StreamMarkerDescription = action.StreamMarkerDescription;
                this.ShowInfoInChat = action.ShowInfoInChat;
            }
            else if (this.ShowUpdateChannelPointRewardGrid)
            {
#pragma warning disable CS0612 // Type or member is obsolete
                if (action.ChannelPointRewardCost >= 0)
                {
                    action.ChannelPointRewardCostString = action.ChannelPointRewardCost.ToString();
                    action.ChannelPointRewardMaxPerStreamString = action.ChannelPointRewardMaxPerStream.ToString();
                    action.ChannelPointRewardMaxPerUserString = action.ChannelPointRewardMaxPerUser.ToString();
                    action.ChannelPointRewardGlobalCooldownString = action.ChannelPointRewardGlobalCooldown.ToString();

                    action.ChannelPointRewardCost = -1;
                    action.ChannelPointRewardMaxPerStream = -1;
                    action.ChannelPointRewardMaxPerUser = -1;
                    action.ChannelPointRewardGlobalCooldown = -1;
                }
#pragma warning restore CS0612 // Type or member is obsolete

                this.existingChannelPointRewardID = action.ChannelPointRewardID;
                if (TwitchRewardMigration.IsAwaitingRecovery(ChannelSession.Settings?.TwitchAuthenticationMigration, action.ChannelPointRewardID))
                {
                    pendingRewardID = action.ChannelPointRewardID;
                }
                this.ChannelPointRewardState = action.ChannelPointRewardState;
                this.ChannelPointRewardPaused = action.ChannelPointRewardPaused;
                this.ChannelPointRewardName = action.ChannelPointRewardName;
                this.ChannelPointRewardDescription = action.ChannelPointRewardDescription;
                this.ChannelPointRewardBackgroundColor = action.ChannelPointRewardBackgroundColor;
                this.ChannelPointRewardCost = action.ChannelPointRewardCostString;
                this.ChannelPointRewardUpdateCooldownsAndLimits = action.ChannelPointRewardUpdateCooldownsAndLimits;
                this.ChannelPointRewardMaxPerStream = action.ChannelPointRewardMaxPerStreamString;
                this.ChannelPointRewardMaxPerUser = action.ChannelPointRewardMaxPerUserString;
                this.ChannelPointRewardGlobalCooldown = action.ChannelPointRewardGlobalCooldownString;
            }
            else if (this.ShowPollGrid)
            {
                this.PollTitle = action.PollTitle;
                this.PollDurationSeconds = action.PollDurationSeconds;
                this.pollChannelPointsCost = action.PollChannelPointsCost;
                this.pollBitsCost = action.PollBitsCost;
                if (action.PollChoices.Count > 0)
                {
                    this.PollChoice1 = action.PollChoices[0];
                }
                if (action.PollChoices.Count > 1)
                {
                    this.PollChoice2 = action.PollChoices[1];
                }
                if (action.PollChoices.Count > 2)
                {
                    this.PollChoice3 = action.PollChoices[2];
                }
                if (action.PollChoices.Count > 3)
                {
                    this.PollChoice4 = action.PollChoices[3];
                }
                if (action.PollChoices.Count > 4)
                {
                    this.PollChoice5 = action.PollChoices[4];
                }
            }
            else if (this.ShowPredictionGrid)
            {
                this.PredictionTitle = action.PredictionTitle;
                this.PredictionDurationSeconds = action.PredictionDurationSeconds;
                if (action.PredictionOutcomes != null && action.PredictionOutcomes.Count > 0)
                {
                    this.PredictionOutcome1 = action.PredictionOutcomes[0];
                }
                if (action.PredictionOutcomes != null && action.PredictionOutcomes.Count > 1)
                {
                    this.PredictionOutcome2 = action.PredictionOutcomes[1];
                }

                foreach (string predictionOutcome in (action.PredictionOutcomes ?? new List<string>()).Skip(PredictionMinimumOutcomes).Take(PredictionMaximumOutcomes - PredictionMinimumOutcomes))
                {
                    this.AddPredictionOutcome(predictionOutcome);
                }
            }
            else if (this.ShowSendAnnouncementGrid)
            {
                this.Message = action.Message;
                this.SelectedAnnouncementColor = action.Color;
                this.SendAnnouncementAsStreamer = action.SendAnnouncementAsStreamer;
            }
            else if (this.ShowSetContentClassificationLabelsGrid)
            {
                this.existingContentClassificationLabelIDs = action.ContentClassificationLabelIDs;
            }
            else if (this.ShowSetChatSettingsGrid)
            {
                if (action.ChatSettingsSlowModeDuration != null)
                {
                    this.ChatSettingsSlowMode = action.ChatSettingsSlowModeDuration.GetValueOrDefault() > 0;
                    this.ChatSettingsSlowModeDuration = action.ChatSettingsSlowModeDuration.GetValueOrDefault();
                }
                if (action.ChatSettingsFollowerModeDuration != null)
                {
                    this.ChatSettingsFollowerMode = action.ChatSettingsFollowerModeDuration.GetValueOrDefault() > 0;
                    this.ChatSettingsFollowerModeDuration = action.ChatSettingsFollowerModeDuration.GetValueOrDefault();
                }
                if (action.ChatSettingsNonModeratorChatDuration != null)
                {
                    this.ChatSettingsNonModeratorChat = action.ChatSettingsNonModeratorChatDuration.GetValueOrDefault() > 0;
                    this.SelectedChatSettingsNonModeratorChatDuration = action.ChatSettingsNonModeratorChatDuration.GetValueOrDefault();
                }
                this.ChatSettingsSubscriberMode = action.ChatSettingsSubscriberMode;
                this.ChatSettingsEmoteMode = action.ChatSettingsEmoteMode;
                this.ChatSettingsUniqueChatMode = action.ChatSettingsUniqueChatMode;
            }
            else if (this.ShowVIPUserSettingsGrid)
            {
                this.Username = action.Username;
                this.ExtendVIPRemoval = action.ExtendVIPRemoval;
                if (action.VIPUserAutomaticRemovalDurationSpan != null)
                {
                    this.SelectedVIPUserAutomaticRemovalDuration = action.VIPUserAutomaticRemovalDurationSpan.Type;
                    this.VIPUserAutomaticRemovalAmount = action.VIPUserAutomaticRemovalDurationSpan.Amount;
                }
            }
            else if (this.ShowWarnUserGrid)
            {
                this.Username = action.Username;
                this.WarnReason = action.WarnReason;
            }
            else if (this.ShowPinMessageGrid)
            {
                this.PinMessageText = action.PinMessageText;
            }
            else if (this.ShowUpdateRedemptionStatusGrid)
            {
                this.SelectedRedemptionStatus = action.RedemptionStatus;
            }
        }

        public TwitchActionEditorControlViewModel() : base()
        {
            this.InitializePredictionCommands();
        }

        public override async Task<Result> Validate()
        {
            if (this.ShowUsernameGrid)
            {
                if (string.IsNullOrEmpty(this.Username))
                {
                    return new Result(MixItUp.Base.Resources.TwitchActionUsernameMissing);
                }
            }
            else if (this.ShowTextGrid)
            {
                if (string.IsNullOrEmpty(this.Text))
                {
                    return new Result(MixItUp.Base.Resources.TwitchActionNameMissing);
                }
            }
            else if (this.ShowStreamMarkerGrid)
            {
                if (!string.IsNullOrEmpty(this.StreamMarkerDescription) && this.StreamMarkerDescription.Length > TwitchActionModel.StreamMarkerMaxDescriptionLength)
                {
                    return new Result(MixItUp.Base.Resources.TwitchActionStreamMarkerDescriptionMustBe140CharactersOrLess);
                }
            }
            else if (this.ShowClipsGrid)
            {
                if (float.TryParse(this.ClipDuration, out float duration))
                {
                    if (duration < 5 || duration > 60)
                    {
                        return new Result(MixItUp.Base.Resources.TwitchClipDurationLimits);
                    }
                }
            }
            else if (this.ShowUpdateChannelPointRewardGrid)
            {
                if (this.ChannelPointReward == null && pendingRewardID == Guid.Empty)
                {
                    return new Result(MixItUp.Base.Resources.TwitchActionChannelPointRewardMissing);
                }
                if (long.TryParse(this.ChannelPointRewardCost, out long cost) && !CustomChannelPointRewardModelBase.IsValidCost(cost))
                {
                    return new Result(CustomChannelPointRewardModelBase.CostRange);
                }
            }
            else if (this.ShowPollGrid)
            {
                if (string.IsNullOrEmpty(this.PollTitle))
                {
                    return new Result(MixItUp.Base.Resources.TwitchActionCreatePollMissingTitle);
                }

                if (this.PollTitle.Length > 60)
                {
                    return new Result(MixItUp.Base.Resources.TwitchActionPollTitleTooLong);
                }

                if (this.PollDurationSeconds <= 0)
                {
                    return new Result(MixItUp.Base.Resources.TwitchActionCreatePollInvalidDuration);
                }

                if (string.IsNullOrEmpty(this.PollChoice1) || string.IsNullOrEmpty(this.PollChoice2))
                {
                    return new Result(MixItUp.Base.Resources.TwitchActionCreatePollTwoOrMoreChoices);
                }

                if ((!string.IsNullOrEmpty(this.PollChoice1) && this.PollChoice1.Length > 25) ||
                    (!string.IsNullOrEmpty(this.PollChoice2) && this.PollChoice2.Length > 25) ||
                    (!string.IsNullOrEmpty(this.PollChoice3) && this.PollChoice3.Length > 25) ||
                    (!string.IsNullOrEmpty(this.PollChoice4) && this.PollChoice4.Length > 25) ||
                    (!string.IsNullOrEmpty(this.PollChoice5) && this.PollChoice5.Length > 25))
                {
                    return new Result(MixItUp.Base.Resources.TwitchActionPollChoicesTooLong);
                }
            }
            else if (this.ShowPredictionGrid)
            {
                if (string.IsNullOrEmpty(this.PredictionTitle))
                {
                    return new Result(MixItUp.Base.Resources.TwitchActionCreatePredictionMissingTitle);
                }

                if (this.PredictionTitle.Length > 45)
                {
                    return new Result(MixItUp.Base.Resources.TwitchActionPredictionTitleTooLong);
                }

                if (this.PredictionDurationSeconds <= 0)
                {
                    return new Result(MixItUp.Base.Resources.TwitchActionCreatePredictionInvalidDuration);
                }

                if (string.IsNullOrEmpty(this.PredictionOutcome1) || string.IsNullOrEmpty(this.PredictionOutcome2))
                {
                    return new Result(MixItUp.Base.Resources.TwitchActionCreatePredictionTwoChoices);
                }

                List<string> predictionOutcomes = this.GetPredictionOutcomes().ToList();
                if (predictionOutcomes.Count < PredictionMinimumOutcomes || predictionOutcomes.Count > PredictionMaximumOutcomes)
                {
                    return new Result(MixItUp.Base.Resources.TwitchActionCreatePredictionTwoChoices);
                }

                if (predictionOutcomes.Any(o => string.IsNullOrEmpty(o)))
                {
                    return new Result(MixItUp.Base.Resources.TwitchActionCreatePredictionTwoChoices);
                }

                if (predictionOutcomes.Any(o => o.Length > PredictionOutcomeMaxLength))
                {
                    return new Result(MixItUp.Base.Resources.TwitchActionPredictionOutcomesTooLong);
                }
            }
            else if (this.ShowSetChatSettingsGrid)
            {
                if (this.ChatSettingsSlowMode == true && (this.ChatSettingsSlowModeDuration < 3 || this.ChatSettingsSlowModeDuration > 120))
                {
                    return new Result(MixItUp.Base.Resources.TwitchActionTimeLengthMissing);
                }

                if (this.ChatSettingsFollowerMode == true && this.ChatSettingsFollowerModeDuration <= 0)
                {
                    return new Result(MixItUp.Base.Resources.TwitchActionTimeLengthMissing);
                }

                if (this.ChatSettingsNonModeratorChat == true && this.SelectedChatSettingsNonModeratorChatDuration <= 0)
                {
                    return new Result(MixItUp.Base.Resources.TwitchActionTimeLengthMissing);
                }
            }
            else if (this.ShowSendAnnouncementGrid)
            {
                if (string.IsNullOrEmpty(this.Message))
                {
                    return new Result(MixItUp.Base.Resources.TwitchActionMessageMissing);
                }
            }
            else if (this.ShowVIPUserSettingsGrid)
            {
                if (string.IsNullOrEmpty(this.Username))
                {
                    return new Result(MixItUp.Base.Resources.TwitchActionUsernameMissing);
                }
            }
            else if (this.ShowWarnUserGrid)
            {
                if (string.IsNullOrEmpty(this.Username))
                {
                    return new Result(MixItUp.Base.Resources.TwitchActionUsernameMissing);
                }
            }
            else if (this.ShowPinMessageGrid)
            {
                if (string.IsNullOrEmpty(this.PinMessageText))
                {
                    return new Result(MixItUp.Base.Resources.TwitchActionMessageMissing);
                }
            }
            return await base.Validate();
        }

        protected override async Task OnOpenInternal()
        {
            await this.TagEditor.OnOpen();
            await this.ContentClassificationLabelsEditor.OnOpen();

            if (ServiceManager.Get<TwitchSession>().IsConnected)
            {
                IEnumerable<CustomChannelPointRewardModel> rewards = await ServiceManager.Get<TwitchSession>().StreamerService.GetCustomChannelPointRewards(ServiceManager.Get<TwitchSession>().StreamerModel, managableRewardsOnly: true);
                if (rewards != null && rewards.Count() > 0)
                {
                    foreach (CustomChannelPointRewardModel channelPoint in rewards.OrderBy(c => c.title))
                    {
                        this.ChannelPointRewards.Add(channelPoint);
                    }

                    if (this.ShowUpdateChannelPointRewardGrid)
                    {
                        this.ChannelPointReward = this.ChannelPointRewards.FirstOrDefault(c => c.id.Equals(this.existingChannelPointRewardID));
                    }
                }

                if (this.existingTags != null)
                {
                    foreach (string tag in this.existingTags)
                    {
                        await this.TagEditor.AddCustomTag(tag);
                    }
                }
                else if (ServiceManager.Get<TwitchSession>().Channel?.tags != null)
                {
                    foreach (string tag in ServiceManager.Get<TwitchSession>().Channel.tags)
                    {
                        await this.TagEditor.AddCustomTag(tag);
                    }
                }

                if (this.existingContentClassificationLabelIDs != null)
                {
                    foreach (string ccl in this.existingContentClassificationLabelIDs)
                    {
                        this.ContentClassificationLabelsEditor.AddLabel(ccl);
                    }
                }
            }
            await base.OnOpenInternal();
        }

        protected override async Task<ActionModelBase> GetActionInternal()
        {
            if (this.ShowUsernameGrid)
            {
                if (this.SelectedActionType == TwitchActionType.SetSuspiciousUserStatus)
                {
                    return TwitchActionModel.CreateSetSuspiciousUserStatusAction(this.Username, this.SelectedSuspiciousUserStatus);
                }
                else if (this.SelectedActionType == TwitchActionType.RemoveSuspiciousUserStatus)
                {
                    return TwitchActionModel.CreateRemoveSuspiciousUserStatusAction(this.Username);
                }
                else if (this.SelectedActionType == TwitchActionType.BlockUser)
                {
                    return TwitchActionModel.CreateBlockUserAction(this.Username, this.SelectedBlockUserReason);
                }
                else if (this.SelectedActionType == TwitchActionType.UnblockUser)
                {
                    return TwitchActionModel.CreateUnblockUserAction(this.Username);
                }
                return TwitchActionModel.CreateUserAction(this.SelectedActionType, this.Username);
            }
            else if (this.ShowTextGrid)
            {
                return TwitchActionModel.CreateTextAction(this.SelectedActionType, this.Text);
            }
            else if (this.ShowSetCustomTagsGrid)
            {
                return TwitchActionModel.CreateSetCustomTagsAction(this.TagEditor.CustomTags.Select(t => t.Tag));
            }
            else if (this.ShowAdGrid)
            {
                return TwitchActionModel.CreateAdAction(this.SelectedAdLength);
            }
            else if (this.ShowClipsGrid)
            {
                return TwitchActionModel.CreateClipAction(this.ShowInfoInChat, this.ClipTitle, this.clipDuration);
            }
            else if (this.ShowStreamMarkerGrid)
            {
                return TwitchActionModel.CreateStreamMarkerAction(this.StreamMarkerDescription);
            }
            else if (this.ShowUpdateChannelPointRewardGrid)
            {
                return TwitchActionModel.CreateUpdateChannelPointReward(this.ChannelPointReward?.id ?? pendingRewardID, this.ChannelPointRewardName, this.ChannelPointRewardDescription, this.ChannelPointRewardState, this.ChannelPointRewardPaused,
                    this.ChannelPointRewardBackgroundColor, this.ChannelPointRewardCost, this.ChannelPointRewardUpdateCooldownsAndLimits, this.ChannelPointRewardMaxPerStream, this.ChannelPointRewardMaxPerUser, this.ChannelPointRewardGlobalCooldown);
            }
            else if (this.ShowPollGrid)
            {
                List<string> choices = new List<string>();
                if (!string.IsNullOrEmpty(this.PollChoice1)) { choices.Add(this.PollChoice1); }
                if (!string.IsNullOrEmpty(this.PollChoice2)) { choices.Add(this.PollChoice2); }
                if (!string.IsNullOrEmpty(this.PollChoice3)) { choices.Add(this.PollChoice3); }
                if (!string.IsNullOrEmpty(this.PollChoice4)) { choices.Add(this.PollChoice4); }
                if (!string.IsNullOrEmpty(this.PollChoice5)) { choices.Add(this.PollChoice5); }
                return TwitchActionModel.CreatePollAction(this.PollTitle, this.PollDurationSeconds, this.pollChannelPointsCost, this.pollBitsCost, choices, await this.ActionEditorList.GetActions());
            }
            else if (this.ShowPredictionGrid)
            {
                return TwitchActionModel.CreatePredictionAction(this.PredictionTitle, this.PredictionDurationSeconds, this.GetPredictionOutcomes(), await this.ActionEditorList.GetActions());
            }
            else if (this.ShowSendAnnouncementGrid)
            {
                return TwitchActionModel.CreateSendChatAnnouncementAction(this.Message, this.SelectedAnnouncementColor, this.SendAnnouncementAsStreamer);
            }
            else if (this.ShowSetContentClassificationLabelsGrid)
            {
                return TwitchActionModel.CreateSetContentClassificationLabelsAction(this.ContentClassificationLabelsEditor.Labels.Select(l => l.Label));
            }
            else if (this.ShowSetChatSettingsGrid)
            {
                int? slowModeDuration = null;
                if (this.ChatSettingsSlowMode != null)
                {
                    slowModeDuration = this.ChatSettingsSlowMode.GetValueOrDefault() ? this.ChatSettingsSlowModeDuration : 0;
                }

                int? followerModeDuration = null;
                if (this.chatSettingsFollowerMode != null)
                {
                    followerModeDuration = this.chatSettingsFollowerMode.GetValueOrDefault() ? this.ChatSettingsFollowerModeDuration : 0;
                }

                int? nonModeratorChatDelayDuration = null;
                if (this.ChatSettingsNonModeratorChat != null)
                {
                    nonModeratorChatDelayDuration = this.ChatSettingsNonModeratorChat.GetValueOrDefault() ? this.SelectedChatSettingsNonModeratorChatDuration : 0;
                }

                return TwitchActionModel.CreateSetChatSettingsAction(slowModeDuration, followerModeDuration, this.ChatSettingsSubscriberMode, this.ChatSettingsEmoteMode, this.ChatSettingsUniqueChatMode, nonModeratorChatDelayDuration);
            }
            else if (this.ShowVIPUserSettingsGrid)
            {
                DurationSpan duration = null;
                if (this.VIPUserAutomaticRemovalAmount > 0)
                {
                    duration = new DurationSpan(this.SelectedVIPUserAutomaticRemovalDuration, this.VIPUserAutomaticRemovalAmount);
                }
                return TwitchActionModel.CreateVIPUserAction(this.Username, duration, this.ExtendVIPRemoval);
            }
            else if (this.ShowWarnUserGrid)
            {
                return TwitchActionModel.CreateWarnUserAction(this.Username, this.WarnReason);
            }
            else if (this.ShowPinMessageGrid)
            {
                return TwitchActionModel.CreatePinMessageAction(this.PinMessageText);
            }
            else if (this.ShowUpdateRedemptionStatusGrid)
            {
                return TwitchActionModel.CreateUpdateRedemptionStatusAction(this.SelectedRedemptionStatus);
            }
            else
            {
                return TwitchActionModel.CreateAction(this.SelectedActionType);
            }
        }

        private void InitializePredictionCommands()
        {
            this.AddPredictionOutcomeCommand = this.CreateCommand(() =>
            {
                this.AddPredictionOutcome();
            });
        }

        private IEnumerable<string> GetPredictionOutcomes()
        {
            List<string> predictionOutcomes = new List<string>() { this.PredictionOutcome1, this.PredictionOutcome2 };
            predictionOutcomes.AddRange(this.PredictionAdditionalOutcomes.Select(o => o.Outcome));
            return predictionOutcomes;
        }

        private void AddPredictionOutcome(string outcome = null)
        {
            if (!this.CanAddPredictionOutcome)
            {
                return;
            }

            this.PredictionAdditionalOutcomes.Add(new TwitchPredictionOutcomeViewModel(this, outcome));
            this.NotifyPropertyChanged(nameof(this.CanAddPredictionOutcome));
            this.NotifyPropertyChanged(nameof(this.TotalPredictionOutcomeCount));
        }

        public void RemovePredictionOutcome(TwitchPredictionOutcomeViewModel outcome)
        {
            if (outcome == null)
            {
                return;
            }

            this.PredictionAdditionalOutcomes.Remove(outcome);
            this.NotifyPropertyChanged(nameof(this.CanAddPredictionOutcome));
            this.NotifyPropertyChanged(nameof(this.TotalPredictionOutcomeCount));
        }
    }
}
