using System.Collections.ObjectModel;
using System.IO.Compression;
using System.Net.Mail;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Picshare.Models;
using Picshare.Services;

namespace Picshare.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    private const string LocalToGoogleDriveAlbumTypeId = "local-to-google-drive";
    private const string LocalAlbumTypeId = "local-file-system";
    private const string UncategorizedReviewTabId = "uncategorized";
    private const string NiceReviewTabId = "nice";
    private const string OkReviewTabId = "ok";
    private const string TrashReviewTabId = "trash";
    private const string UnresolvedDuplicatesReviewTabId = "unresolved-duplicates";
    private const string FlowReviewTabId = "flow";
    private const int DefaultAlbumImageWidth = 4;
    private const int DefaultAlbumImageHeight = 3;
    private const double PhotoViewerDuplicateStripImageHeight = 52;
    private const int MaxRecentAlbumCount = 10;
    private const int RecentPhotoCapacity = 5;
    private const int FeedbackUndoCapacity = 10;
    private const int SelectionHistoryCapacity = 20;

    [ObservableProperty]
    private AlbumTypeOptionViewModel? _selectedAlbumType;

    [ObservableProperty]
    private string _albumTitle = "New album";

    [ObservableProperty]
    private int _targetNicePhotoCount;

    [ObservableProperty]
    private DateTimeOffset? _importDate = DateTimeOffset.Now;

    [ObservableProperty]
    private bool _isFolderDateImportVisible;

    [ObservableProperty]
    private string _folderDateImportSourceText = "";

    [ObservableProperty]
    private string _parentDriveFolderId = "";

    [ObservableProperty]
    private string _googleSignInUrl = "";

    [ObservableProperty]
    private string _googleSignInMessage = "";

    [ObservableProperty]
    private bool _isGoogleSignedIn;

    [ObservableProperty]
    private bool _isGoogleSignInPending;

    [ObservableProperty]
    private string _selectedDriveFolderName = "Please select a folder";

    [ObservableProperty]
    private string _selectedLocalAlbumDestinationName = "Please select a folder";

    [ObservableProperty]
    private string _localAlbumDestinationPath = "";

    [ObservableProperty]
    private bool _isLocalAlbumDestinationSelected;

    [ObservableProperty]
    private bool _isDriveFolderSelected;

    [ObservableProperty]
    private bool _isGoogleAlbumPublic = true;

    [ObservableProperty]
    private string _googleAlbumShareEmail = "";

    [ObservableProperty]
    private string _googleContactSearchText = "";

    [ObservableProperty]
    private string _googleContactSearchStatus = "";

    [ObservableProperty]
    private bool _isDriveFolderPickerVisible;

    [ObservableProperty]
    private bool _isCreateDriveFolderDialogVisible;

    [ObservableProperty]
    private string _currentDriveFolderId = "root";

    [ObservableProperty]
    private string _currentDriveFolderName = "My Drive";

    [ObservableProperty]
    private bool _currentDriveFolderCanBeUsed = true;

    [ObservableProperty]
    private string _newDriveFolderName = "";

    [ObservableProperty]
    private string _openAlbumLink = "";

    [ObservableProperty]
    private bool _hasRecentAlbums;

    [ObservableProperty]
    private bool _isSidebarOpen;

    [ObservableProperty]
    private bool _isCreateSidebarExpanded;

    [ObservableProperty]
    private bool _isOpenSidebarExpanded;

    [ObservableProperty]
    private bool _hasSidebarRecentAlbums;

    [ObservableProperty]
    private string _shareLink = "";

    [ObservableProperty]
    private string _driveFolderLink = "";

    [ObservableProperty]
    private string _currentAlbumTitle = "";

    [ObservableProperty]
    private string _albumWorkflowStatus = "";

    [ObservableProperty]
    private string _status = "Create a Google Drive album or open a shared Picshare link.";

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private int _mainTabIndex;

    [ObservableProperty]
    private RecentAlbumViewModel? _currentSidebarAlbum;

    [ObservableProperty]
    private bool _isSettingsPanelVisible;

    [ObservableProperty]
    private string _anonymousReviewerName = "";

    [ObservableProperty]
    private int _maximumParallelism = LocalUserSettings.DefaultMaximumParallelism;

    [ObservableProperty]
    private int _numberOfPicturesPerRow = LocalUserSettings.DefaultPicturesPerRow;

    [ObservableProperty]
    private bool _fixedHeader = true;

    [ObservableProperty]
    private bool _fixedTabs = true;

    [ObservableProperty]
    private bool _fixedActionPanel = true;

    [ObservableProperty]
    private bool _showPhotoViewerPreviousNextButtons = true;

    [ObservableProperty]
    private bool _categoryButtons = true;

    [ObservableProperty]
    private bool _rotationButtons = true;

    [ObservableProperty]
    private bool _stretchThumbnailToFit;

    [ObservableProperty]
    private bool _preloadImagesWhileScrolling;

    [ObservableProperty]
    private int _zoomPower = LocalUserSettings.DefaultZoomPower;

    [ObservableProperty]
    private string _photoViewerAspectRatioMode = LocalUserSettings.DefaultPhotoViewerAspectRatioMode;

    [ObservableProperty]
    private int _albumFastThumbnailMemoryCacheSizeMb = 256;

    [ObservableProperty]
    private int _albumDetailedThumbnailMemoryCacheSizeMb = 512;

    [ObservableProperty]
    private int _albumOriginalImageMemoryCacheSizeMb = 256;

    [ObservableProperty]
    private int _albumFastThumbnailBitmapCacheSizeMb = 64;

    [ObservableProperty]
    private int _albumDetailedThumbnailBitmapCacheSizeMb = 128;

    [ObservableProperty]
    private int _albumOriginalImageBitmapCacheSizeMb = 64;

    [ObservableProperty]
    private int _albumFastThumbnailDiskCacheSizeMb = 512;

    [ObservableProperty]
    private int _albumDetailedThumbnailDiskCacheSizeMb = 2048;

    [ObservableProperty]
    private int _albumOriginalImageDiskCacheSizeMb = 2048;

    [ObservableProperty]
    private string _pictureDefaultDownloadDirectoryPath = "";

    [ObservableProperty]
    private string _uncategorizedDefaultDownloadDirectoryPath = "";

    [ObservableProperty]
    private string _niceDefaultDownloadDirectoryPath = "";

    [ObservableProperty]
    private string _okDefaultDownloadDirectoryPath = "";

    [ObservableProperty]
    private string _trashDefaultDownloadDirectoryPath = "";

    [ObservableProperty]
    private bool _isPhotoViewerVisible;

    [ObservableProperty]
    private string _photoViewerTitle = "";

    [ObservableProperty]
    private string _photoViewerStatus = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PhotoViewerImageTransform))]
    [NotifyPropertyChangedFor(nameof(PhotoViewerImageSwapsAxes))]
    private Bitmap? _photoViewerImage;
    private AlbumImageBitmapLease? _photoViewerImageLease;
    private bool _isApplyingPhotoViewerImageLease;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PreviousRecentPhotoIconTransform))]
    private Bitmap? _previousRecentPhotoIconImage;
    private AlbumImageBitmapLease? _previousRecentPhotoIconImageLease;
    private bool _isApplyingPreviousRecentPhotoIconImageLease;
    private long _previousRecentPhotoIconImageLoadVersion;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PhotoViewerImageTransform))]
    [NotifyPropertyChangedFor(nameof(PhotoViewerImageSwapsAxes))]
    private int _photoViewerRotationDegrees;

    [ObservableProperty]
    private bool _isPhotoViewerActionsVisible = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAlbumModalDialogsVisible))]
    private bool _isGoogleAuthorizationRequired;

    [ObservableProperty]
    private string _googleAuthorizationMessage = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAlbumModalDialogsVisible))]
    private bool _isFeedbackConflictNoticeVisible;

    [ObservableProperty]
    private string _feedbackConflictMessage = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAlbumModalDialogsVisible))]
    private bool _isCommitConfirmationVisible;

    [ObservableProperty]
    private string _commitConfirmationMessage = "";

    [ObservableProperty]
    private bool _isFeedbackCommitted;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAlbumModalDialogsVisible))]
    private bool _isPassConfirmationVisible;

    [ObservableProperty]
    private string _passConfirmationMessage = "";

    [ObservableProperty]
    private bool _isFeedbackPassed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAlbumModalDialogsVisible))]
    private bool _isLeaveConfirmationVisible;

    [ObservableProperty]
    private string _leaveConfirmationMessage = "";

    [ObservableProperty]
    private bool _isFeedbackLeft;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAlbumModalDialogsVisible))]
    private bool _isCollectFeedbackConfirmationVisible;

    [ObservableProperty]
    private string _collectFeedbackConfirmationMessage = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAlbumModalDialogsVisible))]
    private bool _isFinalizeConfirmationVisible;

    [ObservableProperty]
    private string _finalizeConfirmationMessage = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAlbumModalDialogsVisible))]
    private bool _isRandomVerdictConfirmationVisible;

    [ObservableProperty]
    private string _randomVerdictConfirmationMessage = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAlbumModalDialogsVisible))]
    private bool _isDeleteAlbumConfirmationVisible;

    [ObservableProperty]
    private string _deleteAlbumConfirmationMessage = "";

    [ObservableProperty]
    private bool _canDeleteAlbum;

    [ObservableProperty]
    private bool _canCollectFeedback;

    [ObservableProperty]
    private bool _isCollectFeedbackVisible;

    [ObservableProperty]
    private bool _canStartNextRound;

    [ObservableProperty]
    private bool _canApplyRandomVerdict;

    [ObservableProperty]
    private bool _canFinalizeFeedback;

    [ObservableProperty]
    private bool _canModifyFeedback;

    [ObservableProperty]
    private bool _canCommitFeedback;

    [ObservableProperty]
    private string _commitFeedbackStatus = "";

    [ObservableProperty]
    private bool _canPassFeedback;

    [ObservableProperty]
    private bool _canLeaveFeedback;

    [ObservableProperty]
    private bool _isStandardFeedbackActionsVisible;

    [ObservableProperty]
    private bool _isLeaveFeedbackVisible;

    [ObservableProperty]
    private bool _isLeaveFeedbackMenuItemVisible;

    [ObservableProperty]
    private string _finalizedFeedbackMessage = "";

    [ObservableProperty]
    private bool _canUseAlbumMoreMenu;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAlbumModalDialogsVisible))]
    private bool _isAlbumDownloadDialogVisible;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAlbumModalDialogsVisible))]
    private bool _isAlbumDownloadProgressVisible;

    [ObservableProperty]
    private string _albumDownloadProgressMessage = "";

    [ObservableProperty]
    private string _albumDownloadProgressWarning = "";

    [ObservableProperty]
    private int _albumDownloadProgressValue;

    [ObservableProperty]
    private int _albumDownloadProgressMaximum = 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAlbumModalDialogsVisible))]
    private bool _isAlbumCreationProgressVisible;

    [ObservableProperty]
    private string _albumCreationProgressMessage = "";

    [ObservableProperty]
    private string _albumCreationProgressWarning = "";

    [ObservableProperty]
    private int _albumCreationProgressValue;

    [ObservableProperty]
    private int _albumCreationProgressMaximum = 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAlbumModalDialogsVisible))]
    private bool _isAlbumDeletionProgressVisible;

    [ObservableProperty]
    private string _albumDeletionProgressMessage = "";

    [ObservableProperty]
    private string _albumDeletionProgressWarning = "";

    [ObservableProperty]
    private int _albumDeletionProgressValue;

    [ObservableProperty]
    private int _albumDeletionProgressMaximum = 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAlbumModalDialogsVisible))]
    private bool _isAlbumOpenProgressVisible;

    [ObservableProperty]
    private string _albumOpenProgressMessage = "";

    [ObservableProperty]
    private int _albumOpenProgressValue;

    [ObservableProperty]
    private int _albumOpenProgressMaximum = 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAlbumModalDialogsVisible))]
    private bool _isCancelAlbumDeletionConfirmationVisible;

    [ObservableProperty]
    private string _cancelAlbumDeletionConfirmationMessage = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAlbumModalDialogsVisible))]
    private bool _isClearAlbumDestinationConfirmationVisible;

    [ObservableProperty]
    private string _clearAlbumDestinationConfirmationMessage = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAlbumModalDialogsVisible))]
    private bool _isPublicGoogleAlbumConfirmationVisible;

    [ObservableProperty]
    private string _publicGoogleAlbumConfirmationMessage = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAlbumModalDialogsVisible))]
    private bool _isInfrastructureErrorVisible;

    [ObservableProperty]
    private string _infrastructureErrorMessage = "";

    [ObservableProperty]
    private bool _canMarkCurrentPhotoUncategorized;

    [ObservableProperty]
    private bool _canMarkCurrentPhotoNice;

    [ObservableProperty]
    private bool _canMarkCurrentPhotoOk;

    [ObservableProperty]
    private bool _canMarkCurrentPhotoTrash;

    [ObservableProperty]
    private bool _canShowCurrentPhotoTrashAction;

    [ObservableProperty]
    private bool _shouldShowCurrentPhotoUncategorizedAction;

    [ObservableProperty]
    private bool _shouldShowCurrentPhotoNiceAction;

    [ObservableProperty]
    private bool _shouldShowCurrentPhotoOkAction;

    [ObservableProperty]
    private bool _shouldShowCurrentPhotoTrashAction;

    [ObservableProperty]
    private bool _canNavigatePhotoViewerCategory;

    [ObservableProperty]
    private bool _canDownloadCurrentPhoto;

    [ObservableProperty]
    private int _selectedPhotoCount;

    [ObservableProperty]
    private bool _isBulkPhotoActionPanelVisible;

    [ObservableProperty]
    private string _bulkSelectionStatus = "";

    [ObservableProperty]
    private bool _canMarkSelectedPhotosUncategorized;

    [ObservableProperty]
    private bool _canMarkSelectedPhotosNice;

    [ObservableProperty]
    private bool _canMarkSelectedPhotosOk;

    [ObservableProperty]
    private bool _canMarkSelectedPhotosTrash;

    [ObservableProperty]
    private bool _canShowSelectedPhotosTrashAction;

    [ObservableProperty]
    private bool _shouldShowSelectedPhotosUncategorizedAction;

    [ObservableProperty]
    private bool _shouldShowSelectedPhotosNiceAction;

    [ObservableProperty]
    private bool _shouldShowSelectedPhotosOkAction;

    [ObservableProperty]
    private bool _shouldShowSelectedPhotosTrashAction;

    [ObservableProperty]
    private bool _canDownloadSelectedPhotos;

    [ObservableProperty]
    private bool _canRotateSelectedPhotos;

    [ObservableProperty]
    private bool _canMarkSelectedPhotosAsDuplicates;

    [ObservableProperty]
    private bool _canRemoveCurrentPhotoFromDuplicates;

    [ObservableProperty]
    private bool _canMarkCurrentPhotoSameAsPrevious;

    [ObservableProperty]
    private bool _isPhotoViewerDuplicateStripVisible;

    [ObservableProperty]
    private bool _isCurrentPhotoBestInDuplicateGroup;

    [ObservableProperty]
    private bool _isAuthorFlowVisible;

    [ObservableProperty]
    private bool _isRegularFlowVisible;

    [ObservableProperty]
    private bool _isFinalizedFlowVisible;

    [ObservableProperty]
    private string _flowStatus = "";

    [ObservableProperty]
    private AlbumPhotoSourceViewModel? _selectedAlbumPhoto;

    [ObservableProperty]
    private int _selectedAlbumPhotoSourceCount;

    [ObservableProperty]
    private bool _isAlbumPhotoSourceActionPanelVisible;

    [ObservableProperty]
    private string _albumPhotoSourceSelectionStatus = "";

    public ObservableCollection<AlbumTypeOptionViewModel> AlbumTypes { get; } = new()
    {
        new AlbumTypeOptionViewModel(
            LocalToGoogleDriveAlbumTypeId,
            "Upload local photos to Google Drive",
            "Create a trusted shared Drive folder from local photos captured on the selected date."),
        new AlbumTypeOptionViewModel(
            LocalAlbumTypeId,
            "Create local album",
            "Create an album in a local or shared filesystem folder.")
    };

    public bool IsAlbumSettingsVisible => SelectedAlbumType is not null;

    public bool IsCreateViewVisible => MainTabIndex == 0;

    public bool IsOpenViewVisible => MainTabIndex == 1;

    public bool IsSettingsViewVisible => MainTabIndex == 2;

    public bool HasCurrentSidebarAlbum => CurrentSidebarAlbum is not null;

    public string ActiveReviewTabId => _activeReviewTabId;

    public bool IsUncategorizedReviewTabSelected => string.Equals(_activeReviewTabId, UncategorizedReviewTabId, StringComparison.Ordinal);

    public bool IsNiceReviewTabSelected => string.Equals(_activeReviewTabId, NiceReviewTabId, StringComparison.Ordinal);

    public bool IsOkReviewTabSelected => string.Equals(_activeReviewTabId, OkReviewTabId, StringComparison.Ordinal);

    public bool IsTrashReviewTabSelected => string.Equals(_activeReviewTabId, TrashReviewTabId, StringComparison.Ordinal);

    public bool IsUnresolvedDuplicatesReviewTabSelected => string.Equals(_activeReviewTabId, UnresolvedDuplicatesReviewTabId, StringComparison.Ordinal);

    public bool IsFlowReviewTabSelected => string.Equals(_activeReviewTabId, FlowReviewTabId, StringComparison.Ordinal);

    public bool IsFlowReviewTabVisible => IsAuthorFlowVisible;

    public bool IsFooterTodoActionVisible => !IsUncategorizedReviewTabSelected;

    public bool IsFooterNiceActionVisible => !IsNiceReviewTabSelected;

    public bool IsFooterOkActionVisible => !IsOkReviewTabSelected;

    public bool CanOpenAlbumLink => IsSupportedAlbumLink(OpenAlbumLink);

    public bool IsAlbumHeaderActionsVisible => Photos.Count > 0;

    public bool IsOpenAlbumHeaderActionsVisible => IsOpenViewVisible && IsAlbumHeaderActionsVisible;

    public bool IsOpenAlbumWorkflowStatusVisible => IsOpenViewVisible && IsAlbumWorkflowStatusVisible;

    public bool IsCommitFeedbackMenuItemVisible => _feedbackSession is not null && !_isFeedbackFinalized;

    public string CommitFeedbackMenuComment
    {
        get
        {
            if (CanCommitFeedback || !IsCommitFeedbackMenuItemVisible)
            {
                return "";
            }

            var visiblePhotos = GetVisiblePhotos().ToList();
            var targetNiceCount = _currentManifest?.TargetNicePhotoCount ?? Math.Max(0, TargetNicePhotoCount);
            var niceCount = visiblePhotos.Count(photo => string.Equals(photo.Category, "nice", StringComparison.Ordinal));
            if (niceCount != targetNiceCount)
            {
                return $"Expecting {targetNiceCount} nice pictures";
            }

            var uncategorizedCount = visiblePhotos.Count(photo => !photo.IsFrozen && string.IsNullOrWhiteSpace(photo.Category));
            if (uncategorizedCount > 0)
            {
                return "Expecting 0 Todo pictures";
            }

            return "Waiting for the author to proceed";
        }
    }

    public bool HasCommitFeedbackMenuComment => !string.IsNullOrWhiteSpace(CommitFeedbackMenuComment);

    public bool IsAlbumProgressDialogsVisible =>
        IsAlbumOpenProgressVisible || IsAlbumDownloadProgressVisible || IsAlbumCreationProgressVisible || IsAiPhotoProgressVisible;

    public bool IsAlbumModalDialogsVisible =>
        IsAiDuplicateDialogVisible || IsAiRotationDialogVisible || IsAiDuplicateResolutionDialogVisible ||
        IsGoogleAuthorizationRequired ||
        IsAlbumDownloadDialogVisible ||
        IsAlbumProgressDialogsVisible ||
        IsClearAlbumDestinationConfirmationVisible ||
        IsInfrastructureErrorVisible ||
        IsPublicGoogleAlbumConfirmationVisible ||
        IsAlbumDeletionProgressVisible ||
        IsCancelAlbumDeletionConfirmationVisible ||
        IsFeedbackConflictNoticeVisible ||
        IsCommitConfirmationVisible ||
        IsPassConfirmationVisible ||
        IsCollectFeedbackConfirmationVisible ||
        IsFinalizeConfirmationVisible ||
        IsRandomVerdictConfirmationVisible ||
        IsDeleteAlbumConfirmationVisible ||
        IsLeaveConfirmationVisible;

    public bool IsAlbumDownloadProgressWarningVisible => !string.IsNullOrWhiteSpace(AlbumDownloadProgressWarning);

    public bool IsAlbumCreationProgressWarningVisible => !string.IsNullOrWhiteSpace(AlbumCreationProgressWarning);

    public bool IsAlbumDeletionProgressWarningVisible => !string.IsNullOrWhiteSpace(AlbumDeletionProgressWarning);

    public bool IsGoogleDriveAlbumSettingsVisible => SelectedAlbumType?.Id == LocalToGoogleDriveAlbumTypeId;

    public bool IsLocalAlbumSettingsVisible => SelectedAlbumType?.Id == LocalAlbumTypeId;

    public bool IsGoogleAlbumRestricted
    {
        get => !IsGoogleAlbumPublic;
        set => IsGoogleAlbumPublic = !value;
    }

    public bool IsGoogleAlbumRestrictedSharingVisible => IsGoogleDriveAlbumSettingsVisible && !IsGoogleAlbumPublic;

    public bool HasGoogleContactSuggestions => GoogleContactSuggestions.Count > 0;

    public bool IsCreateResultVisible => !string.IsNullOrWhiteSpace(ShareLink);

    public bool IsGoogleSignInInstructionVisible => !string.IsNullOrWhiteSpace(GoogleSignInUrl) && IsGoogleSignInPending;

    public bool IsImportCandidatesVisible => ImportCandidates.Count > 0;

    public string GoogleConnectionStatus => IsGoogleSignedIn
        ? string.IsNullOrWhiteSpace(_googleTokenSet?.Email)
            ? "Connected"
            : $"Connected as {_googleTokenSet.Email}"
        : IsGoogleSignInPending
            ? "Waiting for consent"
            : "Not connected";

    public string GoogleAuthorizationStatus => IsGoogleSignedIn
        ? string.IsNullOrWhiteSpace(_googleTokenSet?.Email)
            ? "Signed in"
            : _googleTokenSet.Email
        : IsGoogleSignInPending
            ? "Waiting for consent"
            : "Signed out";

    public bool IsGoogleSignedOut => !IsGoogleSignedIn;

    public bool IsAlbumWorkflowStatusVisible => !string.IsNullOrWhiteSpace(AlbumWorkflowStatus);

    public ObservableCollection<AlbumPhotoSourceViewModel> AlbumPhotos { get; } = new();

    public ObservableCollection<AlbumPhotoSourceRowViewModel> AlbumPhotoRows { get; } = new();

    public ObservableCollection<AlbumPhotoSourceViewModel> ImportCandidates { get; } = new();

    public ObservableCollection<AlbumPhotoSourceRowViewModel> ImportCandidateRows { get; } = new();

    public ObservableCollection<DriveItemViewModel> DriveItems { get; } = new();

    public ObservableCollection<SharedGoogleAccountViewModel> SharedGoogleAccounts { get; } = new();

    public ObservableCollection<GoogleContactSuggestionViewModel> GoogleContactSuggestions { get; } = new();

    public ObservableCollection<AlbumPhotoViewModel> Photos { get; } = new();

    public ObservableCollection<AlbumPhotoViewModel> PhotoViewerDuplicatePhotos { get; } = new();

    public ObservableCollection<RecentAlbumViewModel> RecentAlbums { get; } = new();

    public ObservableCollection<RecentAlbumViewModel> SidebarRecentAlbums { get; } = new();

    public ObservableCollection<RecentPhotoViewModel> RecentPhotos { get; } = new();

    public ObservableCollection<object> UncategorizedPhotoGroups { get; } = new();

    public ObservableCollection<object> NicePhotoGroups { get; } = new();

    public ObservableCollection<object> OkPhotoGroups { get; } = new();

    public ObservableCollection<object> TrashPhotoGroups { get; } = new();

    public ObservableCollection<object> UnresolvedDuplicatePhotoGroups { get; } = new();

    public ObservableCollection<ReviewerFeedbackFlowItemViewModel> CommittedReviewers { get; } = new();

    public ObservableCollection<ReviewerFeedbackFlowItemViewModel> PassedReviewers { get; } = new();

    public ObservableCollection<ReviewerFeedbackFlowItemViewModel> LeftReviewers { get; } = new();

    public ObservableCollection<ReviewerFeedbackFlowItemViewModel> InProgressReviewers { get; } = new();

    public ObservableCollection<WorkflowHistoryEntryViewModel> WorkflowHistory { get; } = new();

    public ObservableCollection<AlbumDownloadCategoryViewModel> AlbumDownloadCategories { get; } = new();

    public string UncategorizedTabHeader => $"Todo ({GetVisiblePhotos().Count(photo => string.IsNullOrWhiteSpace(photo.Category))})";

    public string NiceTabHeader => $"Nice ({GetVisiblePhotos().Count(photo => string.Equals(photo.Category, "nice", StringComparison.Ordinal))})";

    public string OkTabHeader => $"Okay ({GetVisiblePhotos().Count(photo => string.Equals(photo.Category, "ok", StringComparison.Ordinal))})";

    public string TrashTabHeader => $"Trash ({GetVisiblePhotos().Count(photo => string.Equals(photo.Category, "trash", StringComparison.Ordinal))})";

    public string UnresolvedDuplicatesTabHeader => $"Unresolved duplicates ({GetUnresolvedDuplicatePhotos().Count()})";

    public bool HasUnresolvedDuplicatePhotos => GetUnresolvedDuplicatePhotos().Any();

    public string FlowTabHeader => "Flow";

    public string CommittedReviewersHeader => $"Committed reviewers ({CommittedReviewers.Count})";

    public string PassedReviewersHeader => $"Passed ({PassedReviewers.Count})";

    public string LeftReviewersHeader => $"Left ({LeftReviewers.Count})";

    public string InProgressReviewersHeader => $"In progress ({InProgressReviewers.Count})";

    public string WorkflowHistoryHeader => $"Workflow history ({WorkflowHistory.Count})";

    private readonly GoogleDriveAlbumPublisher _publisher = new();
    private readonly LocalFileSystemAlbumPublisher _localPublisher = new();
    private readonly AlbumLoader _albumLoader;
    private readonly LocalPhotoScanner _photoScanner = new();
    private readonly GoogleOAuthClient _oauthClient = new();
    private readonly GoogleUserInfoClient _googleUserInfoClient = new();
    private readonly PicshareSettingsProvider _settingsProvider = new();
    private readonly LocalUserSettingsStore _localUserSettingsStore;
    private readonly AlbumOpenHistoryStore _albumOpenHistoryStore;
    private readonly PersistentAlbumCreationService _albumCreationService;
    private readonly GoogleOAuthTokenStore _tokenStore;
    private readonly ReviewerFeedbackService _reviewerFeedbackService;
    private readonly ImageCacheService _imageCache;
    private readonly AlbumImageListLoader _albumImageListLoader;
    private readonly AlbumDeletionService _albumDeletionService;
    private readonly HttpClient _imageHttpClient;
    private readonly List<IStorageFolder> _folderDateImportFolders = new();
    private readonly List<DriveFolderLocation> _driveFolderPath = new();
    private readonly List<SelectionHistoryEntry> _selectionUndoHistory = new();
    private readonly List<SelectionHistoryEntry> _selectionRedoHistory = new();
    private readonly List<FeedbackUndoEntry> _feedbackRedoHistory = new();
    private GoogleOAuthTokenSet? _googleTokenSet;
    private CancellationTokenSource? _googleSignInCancellation;
    private CancellationTokenSource? _photoViewerCancellation;
    private CancellationTokenSource? _feedbackSyncCancellation;
    private CancellationTokenSource? _flowMonitorCancellation;
    private CancellationTokenSource? _albumDownloadCancellation;
    private CancellationTokenSource? _albumCreationCancellation;
    private CancellationTokenSource? _albumDeletionCancellation;
    private CancellationTokenSource? _albumOpenCancellation;
    private PendingAlbumCreation? _activePendingAlbumCreation;
    private AlbumManifest? _activeDeletingAlbumManifest;
    private PendingAlbumCreation? _failedPendingAlbumCreation;
    private AlbumManifest? _failedDeletingAlbumManifest;
    private AlbumManifest? _currentManifest;
    private AlbumManifest? _pendingGoogleAuthorizationManifest;
    private string? _pendingGoogleAuthorizationLink;
    private readonly SemaphoreSlim _googleMediaTokenGate = new(1, 1);
    private AlbumPhotoViewModel? _selectedViewedPhoto;
    private string _selectedViewedPhotoSourceCategory = "";
    private string _selectedViewedPhotoSourceReviewTabId = UncategorizedReviewTabId;
    private bool _isPhotoViewerDuplicateStripNavigationActive;
    private ReviewerFeedbackSession? _feedbackSession;
    private ReviewerFeedbackDatabase? _feedbackDatabase;
    private ReviewerFeedbackStatus? _feedbackStatus;
    private FeedbackReviewerIdentity? _currentReviewerIdentity;
    private readonly Dictionary<string, IReadOnlyList<AlbumPhotoViewModel>> _duplicateGroupsById = new(StringComparer.Ordinal);
    private bool _isFlowTabActive;
    private string _activeReviewTabId = UncategorizedReviewTabId;
    private int _settingsReturnTabIndex;
    private int _unfrozenCollectedPhotoCount;
    private bool _hasCollectedFeedback;
    private bool _isFeedbackFinalized;
    private string _lastOpenAlbumLink = "";
    private readonly List<FeedbackUndoEntry> _feedbackUndoHistory = new();
    private readonly SemaphoreSlim _feedbackSyncGate = new(1);
    private readonly SemaphoreSlim _feedbackSyncWake = new(0);
    private string? _driveNextPageToken;
    private bool _isBulkPhotoActionPanelPinned;
    private bool _isBulkPhotoActionPanelCollapsed;
    private int _lastBulkSelectedPhotoCount;
    private double _lastAlbumPhotoListWidth;
    private readonly HashSet<AlbumPhotoViewModel> _visibleAlbumPhotoViewport = new();
    private bool _isLoadingLocalUserSettings;
    private bool _googleOtherContactSearchWarmedUp;
    private Guid? _albumCreationLongRunningOperationId;
    private Guid? _albumDeletionLongRunningOperationId;
    private Guid? _albumDownloadLongRunningOperationId;
    private Guid? _albumOpenLongRunningOperationId;

    public bool HasMoreDriveItems => !string.IsNullOrWhiteSpace(_driveNextPageToken);

    public bool CanUndoFeedbackAction => CanModifyFeedback && _feedbackUndoHistory.Count > 0;

    public bool CanRedoFeedbackAction => CanModifyFeedback && _feedbackRedoHistory.Count > 0;

    public string UndoFeedbackActionDescription => _feedbackUndoHistory.LastOrDefault()?.Description ?? "";

    public string RedoFeedbackActionDescription => _feedbackRedoHistory.LastOrDefault()?.Description ?? "";

    public string SelectedPhotoCountText => $"({SelectedPhotoCount})";

    public bool HasRecentPhotos => RecentPhotos.Count > 0;

    public bool CanOpenPreviousRecentPhoto => RecentPhotos.Count > 1;

    public IEnumerable<RecentPhotoViewModel> PhotoViewerRecentPhotos => RecentPhotos.Skip(1);

    public AlbumPhotoViewModel? PreviousRecentPhoto => RecentPhotos.Count > 1 ? RecentPhotos[1].Photo : null;

    public string PreviousRecentPhotoButtonTip => PreviousRecentPhoto is { } photo
        ? $"Previous - {photo.FileName}"
        : "Previous";

    public bool IsCurrentPhotoInDuplicateGroup => _selectedViewedPhoto is not null &&
        !string.IsNullOrWhiteSpace(_selectedViewedPhoto.DuplicateGroupId);

    public bool CanShowCurrentPhotoSameAsPreviousMenuItem => !IsCurrentPhotoInDuplicateGroup;

    public bool IsBulkPhotoActionPanelToggleVisible => false;

    public bool IsImageListFooterVisible => IsOpenViewVisible && !_isFlowTabActive;

    public bool CanUndoSelection => _selectionUndoHistory.Count > 0;

    public bool CanRedoSelection => _selectionRedoHistory.Count > 0;

    public bool CanClearSelection => SelectedPhotoCount > 0;

    public bool HasBookmarkedPhoto => ResolveBookmarkedPhoto() is not null;

    public bool CanOpenBookmarkedPhoto => HasBookmarkedPhoto;

    public bool CanSetCurrentPhotoBookmark => _feedbackSession is not null &&
        _feedbackDatabase is not null &&
        _selectedViewedPhoto is not null;

    public bool CanSetSelectedPhotoBookmark => _feedbackSession is not null &&
        _feedbackDatabase is not null &&
        SelectedPhotoCount == 1;

    public string BookmarkedPhotoName => ResolveBookmarkedPhoto()?.FileName ?? "No bookmark";

    public bool IsCurrentPhotoScoreVisible => IsPhotoViewerActionsVisible &&
        _selectedViewedPhoto?.IsScoreVisible == true;

    public string CurrentPhotoScoreText => _selectedViewedPhoto?.ScoreText ?? "";

    public bool IsPhotoViewerOriginalAspectRatioMode => string.Equals(
        PhotoViewerAspectRatioMode,
        LocalUserSettings.DefaultPhotoViewerAspectRatioMode,
        StringComparison.OrdinalIgnoreCase);

    public bool IsPhotoViewerStretchToFitAspectRatioMode => string.Equals(
        PhotoViewerAspectRatioMode,
        "stretch-to-fit",
        StringComparison.OrdinalIgnoreCase);

    public MainViewModel()
    {
        _localUserSettingsStore = new LocalUserSettingsStore(_settingsProvider.LocalStorageRootPath);
        _albumOpenHistoryStore = new AlbumOpenHistoryStore(_settingsProvider.LocalStorageRootPath);
        _albumCreationService = new PersistentAlbumCreationService(_settingsProvider.LocalStorageRootPath);
        _tokenStore = new GoogleOAuthTokenStore(_settingsProvider.LocalStorageRootPath);
        _imageHttpClient = DiagnosticLogging.CreateHttpClient(new GoogleDriveMediaHandler(GetGoogleMediaAccessTokenAsync));
        _albumLoader = new AlbumLoader(_imageHttpClient);
        _reviewerFeedbackService = new ReviewerFeedbackService(_settingsProvider.LocalStorageRootPath);
        _imageCache = new ImageCacheService(_settingsProvider.LocalStorageRootPath);
        _albumImageListLoader = new AlbumImageListLoader(_imageCache, _imageHttpClient,
            summary => DiagnosticLogging.Current.Write("Debug", "ImageLoading", summary));
        _albumDeletionService = new AlbumDeletionService(
            _reviewerFeedbackService,
            _imageCache,
            _settingsProvider.LocalStorageRootPath);
        var localSettings = _localUserSettingsStore.Load();
        var albumOpenHistory = _albumOpenHistoryStore.Load();
        _isLoadingLocalUserSettings = true;
        try
        {
            AnonymousReviewerName = localSettings.AnonymousReviewerName;
            LoadAiResolutionPreferences(localSettings, _settingsProvider.Ai.BatchSize ?? 50);
            DiagnosticLogLevel = DiagnosticLogLevels.Normalize(localSettings.DiagnosticLogLevel);
            DiagnosticLogging.SetLevel(DiagnosticLogLevel);
            MaximumParallelism = NormalizeMaximumParallelism(localSettings.MaximumParallelism);
            NumberOfPicturesPerRow = NormalizeNumberOfPicturesPerRow(localSettings.NumberOfPicturesPerRow);
            FixedHeader = localSettings.FixedHeader ?? _settingsProvider.DefaultSettings.FixedHeader ?? true;
            FixedTabs = localSettings.FixedTabs ?? _settingsProvider.DefaultSettings.FixedTabs ?? true;
            FixedActionPanel = localSettings.FixedActionPanel ?? _settingsProvider.DefaultSettings.FixedActionPanel ?? true;
            ShowPhotoViewerPreviousNextButtons =
                localSettings.ShowPhotoViewerPreviousNextButtons ??
                _settingsProvider.DefaultSettings.ShowPhotoViewerPreviousNextButtons ??
                true;
            CategoryButtons = localSettings.CategoryButtons ?? _settingsProvider.DefaultSettings.CategoryButtons ?? !IsMobilePlatform;
            RotationButtons = localSettings.RotationButtons ?? _settingsProvider.DefaultSettings.RotationButtons ?? true;
            StretchThumbnailToFit = localSettings.StretchThumbnailToFit ?? _settingsProvider.DefaultSettings.StretchThumbnailToFit ?? false;
            SwipeLeftAction = PhotoViewerActionOption.Find(localSettings.SwipeLeftAction, "next").Id;
            SwipeRightAction = PhotoViewerActionOption.Find(localSettings.SwipeRightAction, "previous").Id;
            SwipeTopAction = PhotoViewerActionOption.Find(localSettings.SwipeTopAction, "nice").Id;
            SwipeBottomAction = PhotoViewerActionOption.Find(localSettings.SwipeBottomAction, "okay").Id;
            PreloadImagesWhileScrolling = localSettings.PreloadImagesWhileScrolling ??
                _settingsProvider.DefaultSettings.PreloadImagesWhileScrolling ?? false;
            ZoomPower = NormalizeZoomPower(localSettings.ZoomPower);
            PhotoViewerAspectRatioMode = NormalizePhotoViewerAspectRatioMode(localSettings.PhotoViewerAspectRatioMode);
            AlbumFastThumbnailMemoryCacheSizeMb = NormalizeCacheSizeMb(localSettings.AlbumFastThumbnailMemoryCacheSizeMb, 256);
            AlbumDetailedThumbnailMemoryCacheSizeMb = NormalizeCacheSizeMb(localSettings.AlbumDetailedThumbnailMemoryCacheSizeMb, 512);
            AlbumOriginalImageMemoryCacheSizeMb = NormalizeCacheSizeMb(localSettings.AlbumOriginalImageMemoryCacheSizeMb, 256);
            AlbumFastThumbnailBitmapCacheSizeMb = NormalizeCacheSizeMb(localSettings.AlbumFastThumbnailBitmapCacheSizeMb, 64);
            AlbumDetailedThumbnailBitmapCacheSizeMb = NormalizeCacheSizeMb(localSettings.AlbumDetailedThumbnailBitmapCacheSizeMb, 128);
            AlbumOriginalImageBitmapCacheSizeMb = NormalizeCacheSizeMb(localSettings.AlbumOriginalImageBitmapCacheSizeMb, 64);
            AlbumFastThumbnailDiskCacheSizeMb = NormalizeCacheSizeMb(localSettings.AlbumFastThumbnailDiskCacheSizeMb, 512);
            AlbumDetailedThumbnailDiskCacheSizeMb = NormalizeCacheSizeMb(localSettings.AlbumDetailedThumbnailDiskCacheSizeMb, 2048);
            AlbumOriginalImageDiskCacheSizeMb = NormalizeCacheSizeMb(localSettings.AlbumOriginalImageDiskCacheSizeMb, 2048);
            PictureDefaultDownloadDirectoryPath = GetConfiguredOrDefaultDownloadDirectoryPath(localSettings.PictureDefaultDownloadDirectoryPath);
            UncategorizedDefaultDownloadDirectoryPath = GetConfiguredOrDefaultDownloadDirectoryPath(localSettings.UncategorizedDefaultDownloadDirectoryPath);
            NiceDefaultDownloadDirectoryPath = GetConfiguredOrDefaultDownloadDirectoryPath(localSettings.NiceDefaultDownloadDirectoryPath);
            OkDefaultDownloadDirectoryPath = GetConfiguredOrDefaultDownloadDirectoryPath(localSettings.OkDefaultDownloadDirectoryPath);
            TrashDefaultDownloadDirectoryPath = GetConfiguredOrDefaultDownloadDirectoryPath(localSettings.TrashDefaultDownloadDirectoryPath);
        }
        finally
        {
            _isLoadingLocalUserSettings = false;
        }

        ApplyImageCacheSettings();
        _lastOpenAlbumLink = albumOpenHistory.LastOpenAlbumLink;
        LoadRecentAlbums(albumOpenHistory.RecentAlbums);
        _googleTokenSet = _tokenStore.Load();
        IsGoogleSignedIn = _googleTokenSet is not null;
        ResetCreateInputs();
        _ = InitializeAsync();
    }

    private async Task InitializeAsync()
    {
        await ResumePendingAlbumDeletionsAsync();
        await ResumePendingAlbumCreationAsync();
        await OpenLastAlbumOnStartupAsync(_lastOpenAlbumLink);
    }

    [RelayCommand]
    private void DismissFeedbackConflictNotice()
    {
        IsFeedbackConflictNoticeVisible = false;
        FeedbackConflictMessage = "";
    }

    [RelayCommand]
    private async Task MarkCurrentPhotoUncategorizedAsync()
    {
        await SetCurrentPhotoCategoryAsync("");
    }

    [RelayCommand]
    private async Task MarkCurrentPhotoNiceAsync()
    {
        await SetCurrentPhotoCategoryAsync("nice");
    }

    [RelayCommand]
    private async Task MarkCurrentPhotoOkAsync()
    {
        await SetCurrentPhotoCategoryAsync("ok");
    }

    [RelayCommand]
    private async Task MarkCurrentPhotoTrashAsync()
    {
        await SetCurrentPhotoCategoryAsync("trash");
    }

    [RelayCommand]
    private async Task RotateCurrentPhotoLeftAsync()
    {
        await RotateCurrentPhotoAsync(-90);
    }

    [RelayCommand]
    private async Task RotateCurrentPhotoRightAsync()
    {
        await RotateCurrentPhotoAsync(90);
    }

    [RelayCommand]
    private void SetPhotoViewerOriginalAspectRatio()
    {
        PhotoViewerAspectRatioMode = LocalUserSettings.DefaultPhotoViewerAspectRatioMode;
    }

    [RelayCommand]
    private void SetPhotoViewerStretchToFitAspectRatio()
    {
        PhotoViewerAspectRatioMode = "stretch-to-fit";
    }

    [RelayCommand]
    private async Task MarkSelectedPhotosUncategorizedAsync()
    {
        await SetSelectedPhotosCategoryAsync("");
    }

    [RelayCommand]
    private async Task MarkSelectedPhotosNiceAsync()
    {
        await SetSelectedPhotosCategoryAsync("nice");
    }

    [RelayCommand]
    private async Task MarkSelectedPhotosOkAsync()
    {
        await SetSelectedPhotosCategoryAsync("ok");
    }

    [RelayCommand]
    private async Task MarkSelectedPhotosTrashAsync()
    {
        await SetSelectedPhotosCategoryAsync("trash");
    }

    [RelayCommand]
    private async Task RotateSelectedPhotosLeftAsync()
    {
        await RotateSelectedPhotosAsync(-90);
    }

    [RelayCommand]
    private async Task RotateSelectedPhotosRightAsync()
    {
        await RotateSelectedPhotosAsync(90);
    }

    [RelayCommand]
    private async Task MarkSelectedPhotosAsDuplicatesAsync()
    {
        await MarkSelectedPhotosAsDuplicatesCoreAsync();
    }

    [RelayCommand]
    private async Task MarkCurrentPhotoSameAsPreviousAsync()
    {
        await MarkCurrentPhotoSameAsPreviousCoreAsync();
    }

    [RelayCommand]
    private async Task RemoveCurrentPhotoFromDuplicatesAsync()
    {
        await RemoveCurrentPhotoFromDuplicatesCoreAsync();
    }

    [RelayCommand]
    private async Task ToggleCurrentPhotoBestInDuplicateGroupAsync()
    {
        await ToggleCurrentPhotoBestInDuplicateGroupCoreAsync();
    }

    [RelayCommand]
    private async Task UndoFeedbackActionAsync()
    {
        await UndoFeedbackActionCoreAsync();
    }

    [RelayCommand(CanExecute = nameof(CanRedoFeedbackAction))]
    private async Task RedoFeedbackActionAsync()
    {
        await RedoFeedbackActionCoreAsync();
    }

    [RelayCommand]
    private void ToggleBulkPhotoActionPanel()
    {
        if (_isFlowTabActive)
        {
            return;
        }

        if (SelectedPhotoCount > 0)
        {
            _isBulkPhotoActionPanelCollapsed = !_isBulkPhotoActionPanelCollapsed;
        }
        else
        {
            _isBulkPhotoActionPanelPinned = !_isBulkPhotoActionPanelPinned;
        }

        UpdateBulkPhotoSelectionState();
    }

    [RelayCommand(CanExecute = nameof(CanClearSelection))]
    private void ClearSelectedPhotos()
    {
        var before = CaptureSelectionIds();
        ClearBulkPhotoSelection();
        RecordSelectionChange(before, CaptureSelectionIds());
    }

    [RelayCommand]
    private void SelectAllPhotosInCurrentTab()
    {
        var before = CaptureSelectionIds();
        foreach (var photo in GetPhotosForReviewTab(_activeReviewTabId))
        {
            photo.IsSelectedForBulk = true;
        }

        _isBulkPhotoActionPanelCollapsed = false;
        UpdateBulkPhotoSelectionState();
        RecordSelectionChange(before, CaptureSelectionIds());
    }

    [RelayCommand]
    private void InvertSelectionInCurrentTab()
    {
        var before = CaptureSelectionIds();
        foreach (var photo in GetPhotosForReviewTab(_activeReviewTabId))
        {
            photo.IsSelectedForBulk = !photo.IsSelectedForBulk;
        }

        UpdateBulkPhotoSelectionState();
        RecordSelectionChange(before, CaptureSelectionIds());
    }

    [RelayCommand(CanExecute = nameof(CanUndoSelection))]
    private void UndoSelection()
    {
        if (_selectionUndoHistory.Count == 0)
        {
            return;
        }

        var entry = _selectionUndoHistory[^1];
        _selectionUndoHistory.RemoveAt(_selectionUndoHistory.Count - 1);
        _selectionRedoHistory.Add(entry);
        ApplySelectionIds(entry.BeforeSelectedPhotoIds);
        NotifySelectionHistoryStateChanged();
    }

    [RelayCommand(CanExecute = nameof(CanRedoSelection))]
    private void RedoSelection()
    {
        if (_selectionRedoHistory.Count == 0)
        {
            return;
        }

        var entry = _selectionRedoHistory[^1];
        _selectionRedoHistory.RemoveAt(_selectionRedoHistory.Count - 1);
        _selectionUndoHistory.Add(entry);
        ApplySelectionIds(entry.AfterSelectedPhotoIds);
        NotifySelectionHistoryStateChanged();
    }

    [RelayCommand]
    private void RemoveSelectedAlbumPhotoSources()
    {
        RemoveAlbumPhotos(GetSelectedAlbumPhotoSources());
    }

    [RelayCommand]
    private void SelectAllAlbumPhotoSources()
    {
        foreach (var photo in AlbumPhotos)
        {
            photo.IsSelected = true;
        }

        UpdateAlbumPhotoSourceSelectionState();
    }

    [RelayCommand]
    private void ClearSelectedAlbumPhotoSources()
    {
        ClearAlbumPhotoSourceSelection();
    }

    [RelayCommand]
    private void CommitFeedback()
    {
        if (!CanCommitFeedback)
        {
            return;
        }

        CommitConfirmationMessage = "Commit feedback? You will not be able to modify categories after this.";
        IsCommitConfirmationVisible = true;
    }

    [RelayCommand]
    private void CancelCommitFeedback()
    {
        IsCommitConfirmationVisible = false;
        CommitConfirmationMessage = "";
    }

    [RelayCommand]
    private async Task ConfirmCommitFeedbackAsync()
    {
        if (_feedbackSession is null || _currentReviewerIdentity is null || !CanCommitFeedback)
        {
            IsCommitConfirmationVisible = false;
            return;
        }

        IsCommitConfirmationVisible = false;
        CommitConfirmationMessage = "";

        try
        {
            var backend = await CreateFeedbackBackendAsync(CancellationToken.None);
            var result = await _reviewerFeedbackService.CommitAsync(
                _feedbackSession,
                _currentReviewerIdentity,
                backend,
                CancellationToken.None);

            _feedbackStatus = result.Status;
            IsFeedbackCommitted = true;
            ClearFeedbackUndoHistory();
            UpdateFeedbackControlState();
            UpdateCurrentPhotoActionVisibility();
            await SyncFeedbackAsync();
            Status = result.RemoteWon
                ? "Feedback was already committed remotely. The remote commit was loaded."
                : "Feedback committed.";
        }
        catch (Exception ex)
        {
            DiagnosticLogging.LogException(ex);
            Status = ex.Message;
        }
    }

    [RelayCommand]
    private void PassFeedback()
    {
        if (!CanPassFeedback)
        {
            return;
        }

        PassConfirmationMessage = "Pass on this album? Your feedback will not be taken into account.";
        IsPassConfirmationVisible = true;
    }

    [RelayCommand]
    private void CancelPassFeedback()
    {
        IsPassConfirmationVisible = false;
        PassConfirmationMessage = "";
    }

    [RelayCommand]
    private async Task ConfirmPassFeedbackAsync()
    {
        if (_feedbackSession is null || _currentReviewerIdentity is null || !CanPassFeedback)
        {
            IsPassConfirmationVisible = false;
            return;
        }

        IsPassConfirmationVisible = false;
        PassConfirmationMessage = "";

        try
        {
            var backend = await CreateFeedbackBackendAsync(CancellationToken.None);
            var result = await _reviewerFeedbackService.PassAsync(
                _feedbackSession,
                _currentReviewerIdentity,
                backend,
                CancellationToken.None);

            _feedbackStatus = result.Status;
            IsFeedbackPassed = true;
            ClearFeedbackUndoHistory();
            UpdateFeedbackControlState();
            UpdateCurrentPhotoActionVisibility();
            await SyncFeedbackAsync();
            Status = result.RemoteWon
                ? "Feedback was already passed remotely. The remote pass was loaded."
                : "Feedback passed.";
        }
        catch (Exception ex)
        {
            DiagnosticLogging.LogException(ex);
            Status = ex.Message;
        }
    }

    [RelayCommand]
    private void OpenAlbumDownloadDialog()
    {
        if (Photos.Count == 0)
        {
            Status = "Open an album before downloading it.";
            return;
        }

        AlbumDownloadCategories.Clear();
        AddAlbumDownloadCategory("", "Todo", UncategorizedDefaultDownloadDirectoryPath, "exclude");
        AddAlbumDownloadCategory("nice", "Nice", NiceDefaultDownloadDirectoryPath, "include");
        AddAlbumDownloadCategory("ok", "Okay", OkDefaultDownloadDirectoryPath, IsAuthorFlowVisible ? "archive" : "exclude");
        AddAlbumDownloadCategory("trash", "Trash", TrashDefaultDownloadDirectoryPath, "exclude");
        IsAlbumDownloadDialogVisible = true;
    }

    [RelayCommand]
    private void CancelAlbumDownloadDialog()
    {
        IsAlbumDownloadDialogVisible = false;
    }

    [RelayCommand]
    private async Task DownloadAlbumAsync()
    {
        var categories = AlbumDownloadCategories
            .Where(category => category.SelectedMode.Id != "exclude")
            .ToList();
        if (categories.Count == 0)
        {
            Status = "Select at least one category to download.";
            return;
        }

        foreach (var category in categories)
        {
            if (string.IsNullOrWhiteSpace(category.DestinationDirectoryPath))
            {
                Status = category.SelectedMode.Id == "archive"
                    ? $"Choose a destination archive file for {category.CategoryName}."
                    : $"Choose a destination directory for {category.CategoryName}.";
                return;
            }
        }

        _albumDownloadCancellation?.Cancel();
        _albumDownloadCancellation?.Dispose();
        _albumDownloadCancellation = new CancellationTokenSource();
        var cancellation = _albumDownloadCancellation;

        IsAlbumDownloadDialogVisible = false;
        IsAlbumDownloadProgressVisible = true;
        AlbumDownloadProgressValue = 0;
        AlbumDownloadProgressMaximum = Math.Max(1, categories.Sum(category => GetPhotosForCategory(category.CategoryKey).Count()));
        AlbumDownloadProgressMessage = "Preparing album download...";
        AlbumDownloadProgressWarning = "";
        await using var longRunningOperation = await BeginLongRunningOperationAsync(
            LongRunningOperationKind.Download,
            "Picshare download",
            AlbumDownloadProgressMessage,
            AlbumDownloadProgressValue,
            AlbumDownloadProgressMaximum,
            cancellation.Token);

        try
        {
            foreach (var category in categories)
            {
                cancellation.Token.ThrowIfCancellationRequested();
                var photos = GetPhotosForCategory(category.CategoryKey).ToList();
                if (photos.Count == 0)
                {
                    continue;
                }

                if (category.SelectedMode.Id == "archive")
                {
                    await DownloadAlbumCategoryArchiveAsync(category, photos, cancellation.Token);
                }
                else
                {
                    await DownloadAlbumCategoryFilesAsync(category, photos, cancellation.Token);
                }
            }

            if (ReferenceEquals(_albumDownloadCancellation, cancellation))
            {
                AlbumDownloadProgressMessage = "Album download complete.";
                AlbumDownloadProgressWarning = "";
                Status = "Album download complete.";
            }
        }
        catch (OperationCanceledException)
        {
            if (ReferenceEquals(_albumDownloadCancellation, cancellation))
            {
                AlbumDownloadProgressMessage = "Album download cancelled.";
                AlbumDownloadProgressWarning = "";
                Status = "Album download cancelled.";
            }
        }
        catch (Exception ex)
        {
            DiagnosticLogging.LogException(ex);
            if (ReferenceEquals(_albumDownloadCancellation, cancellation))
            {
                AlbumDownloadProgressMessage = ex.Message;
                AlbumDownloadProgressWarning = "";
                Status = ex.Message;
            }
        }
        finally
        {
            if (ReferenceEquals(_albumDownloadCancellation, cancellation))
            {
                IsAlbumDownloadProgressVisible = false;
                ClearLongRunningOperation(LongRunningOperationKind.Download);
                _albumDownloadCancellation.Dispose();
                _albumDownloadCancellation = null;
            }
        }
    }

    [RelayCommand]
    private void CancelAlbumDownloadProgress()
    {
        UpdateLongRunningOperation(
            _albumDownloadLongRunningOperationId,
            LongRunningOperationKind.Download,
            "Cancelling Picshare download",
            "Stopping download...",
            AlbumDownloadProgressValue,
            AlbumDownloadProgressMaximum);
        _albumDownloadCancellation?.Cancel();
    }

    [RelayCommand]
    private void LeaveFeedback()
    {
        if (!CanLeaveFeedback)
        {
            return;
        }

        LeaveConfirmationMessage = "Leave this album? The author will see that you left.";
        IsLeaveConfirmationVisible = true;
    }

    [RelayCommand]
    private void CancelLeaveFeedback()
    {
        IsLeaveConfirmationVisible = false;
        LeaveConfirmationMessage = "";
    }

    [RelayCommand]
    private async Task ConfirmLeaveFeedbackAsync()
    {
        if (_feedbackSession is null || _currentReviewerIdentity is null || _currentManifest is null || !CanLeaveFeedback)
        {
            IsLeaveConfirmationVisible = false;
            return;
        }

        IsLeaveConfirmationVisible = false;
        LeaveConfirmationMessage = "";
        var manifest = _currentManifest;

        try
        {
            var backend = await CreateFeedbackBackendAsync(CancellationToken.None);
            var result = await _reviewerFeedbackService.LeaveAsync(
                _feedbackSession,
                _currentReviewerIdentity,
                backend,
                CancellationToken.None);

            _feedbackStatus = result.Status;
            IsFeedbackLeft = true;
            ClearFeedbackUndoHistory();
            UpdateFeedbackControlState();
            UpdateCurrentPhotoActionVisibility();
            await SyncFeedbackAsync();
            await CloseOpenedAlbumLocallyAsync(manifest);
            Status = result.RemoteWon
                ? "You had already left this album remotely. The remote state was loaded."
                : "You left the album.";
        }
        catch (Exception ex)
        {
            DiagnosticLogging.LogException(ex);
            Status = ex.Message;
        }
    }

    [RelayCommand]
    private void CollectFeedback()
    {
        if (!CanCollectFeedback)
        {
            return;
        }

        CollectFeedbackConfirmationMessage = "Collect committed feedback and publish the merged categories?";
        IsCollectFeedbackConfirmationVisible = true;
    }

    [RelayCommand]
    private void CancelCollectFeedback()
    {
        IsCollectFeedbackConfirmationVisible = false;
        CollectFeedbackConfirmationMessage = "";
    }

    [RelayCommand]
    private async Task ConfirmCollectFeedbackAsync()
    {
        if (_currentManifest is null || !CanCollectFeedback)
        {
            IsCollectFeedbackConfirmationVisible = false;
            return;
        }

        IsCollectFeedbackConfirmationVisible = false;
        CollectFeedbackConfirmationMessage = "";

        try
        {
            IsBusy = true;
            var backend = await CreateFeedbackBackendAsync(CancellationToken.None);
            var result = await _reviewerFeedbackService.CollectFeedbackAsync(
                _currentManifest,
                backend,
                CancellationToken.None);

            await SyncFeedbackAsync();
            await RefreshFlowAsync(CancellationToken.None);
            _unfrozenCollectedPhotoCount = result.UnfrozenPhotoCount;
            _hasCollectedFeedback = true;
            UpdateFeedbackControlState();
            Status = $"Collected {result.ReviewerCount} feedback(s) for {result.PhotoCount} photo(s).";
        }
        catch (Exception ex)
        {
            DiagnosticLogging.LogException(ex);
            Status = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task StartNextRoundAsync()
    {
        if (_currentManifest is null || !CanStartNextRound)
        {
            return;
        }

        try
        {
            IsBusy = true;
            var backend = await CreateFeedbackBackendAsync(CancellationToken.None);
            var reviewerCount = await _reviewerFeedbackService.StartNextRoundAsync(
                _currentManifest,
                backend,
                CancellationToken.None);

            await SyncFeedbackAsync();
            await RefreshFlowAsync(CancellationToken.None);
            _unfrozenCollectedPhotoCount = 0;
            _hasCollectedFeedback = false;
            _isFeedbackFinalized = false;
            UpdateFeedbackControlState();
            Status = $"Started next round for {reviewerCount} reviewer(s).";
        }
        catch (Exception ex)
        {
            DiagnosticLogging.LogException(ex);
            Status = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void ApplyRandomVerdict()
    {
        if (_currentManifest is null || !CanApplyRandomVerdict)
        {
            return;
        }

        var missingNiceCount = GetMissingCommittedNicePhotoCount();
        RandomVerdictConfirmationMessage =
            $"Randomly mark {missingNiceCount} uncommitted picture(s) as nice, mark the other uncommitted pictures as okay, and freeze all pictures?";
        IsRandomVerdictConfirmationVisible = true;
    }

    [RelayCommand]
    private void CancelRandomVerdict()
    {
        IsRandomVerdictConfirmationVisible = false;
        RandomVerdictConfirmationMessage = "";
    }

    [RelayCommand]
    private async Task ConfirmRandomVerdictAsync()
    {
        if (_currentManifest is null || !CanApplyRandomVerdict)
        {
            IsRandomVerdictConfirmationVisible = false;
            return;
        }

        IsRandomVerdictConfirmationVisible = false;
        RandomVerdictConfirmationMessage = "";

        try
        {
            IsBusy = true;
            var backend = await CreateFeedbackBackendAsync(CancellationToken.None);
            var result = await _reviewerFeedbackService.ApplyRandomVerdictAsync(
                _currentManifest,
                backend,
                CancellationToken.None);

            await SyncFeedbackAsync();
            await RefreshFlowAsync(CancellationToken.None);
            _hasCollectedFeedback = true;
            _isFeedbackFinalized = false;
            _unfrozenCollectedPhotoCount = 0;
            UpdateFeedbackControlState();
            UpdateCurrentPhotoActionVisibility();
            Status = $"Random verdict applied: {result.NicePhotoCount} nice and {result.OkPhotoCount} okay picture(s).";
        }
        catch (Exception ex)
        {
            DiagnosticLogging.LogException(ex);
            Status = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void FinalizeFeedback()
    {
        if (_currentManifest is null || !CanFinalizeFeedback)
        {
            return;
        }

        FinalizeConfirmationMessage = "Finalize this album? Reviewers will no longer be able to modify feedback.";
        IsFinalizeConfirmationVisible = true;
    }

    [RelayCommand]
    private void CancelFinalizeFeedback()
    {
        IsFinalizeConfirmationVisible = false;
        FinalizeConfirmationMessage = "";
    }

    [RelayCommand]
    private async Task ConfirmFinalizeFeedbackAsync()
    {
        if (_currentManifest is null || !CanFinalizeFeedback)
        {
            IsFinalizeConfirmationVisible = false;
            return;
        }

        IsFinalizeConfirmationVisible = false;
        FinalizeConfirmationMessage = "";

        try
        {
            IsBusy = true;
            var backend = await CreateFeedbackBackendAsync(CancellationToken.None);
            var result = await _reviewerFeedbackService.FinalizeAsync(
                _currentManifest,
                backend,
                CancellationToken.None);

            _hasCollectedFeedback = true;
            _isFeedbackFinalized = true;
            _unfrozenCollectedPhotoCount = 0;
            await SyncFeedbackAsync();
            await RefreshFlowAsync(CancellationToken.None);
            UpdateFeedbackControlState();
            UpdateCurrentPhotoActionVisibility();
            Status = $"Finalized album with {result.PhotoCount} photo(s).";
        }
        catch (Exception ex)
        {
            DiagnosticLogging.LogException(ex);
            Status = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void DeleteAlbum()
    {
        if (_currentManifest is null || !CanDeleteAlbum)
        {
            return;
        }

        DeleteAlbumConfirmationMessage = "Delete this album permanently? This will remove the album photos, manifest, and feedback database from its storage backend.";
        IsDeleteAlbumConfirmationVisible = true;
    }

    [RelayCommand]
    private void CancelDeleteAlbum()
    {
        IsDeleteAlbumConfirmationVisible = false;
        DeleteAlbumConfirmationMessage = "";
    }

    [RelayCommand]
    private async Task ConfirmDeleteAlbumAsync()
    {
        if (_currentManifest is null || _currentReviewerIdentity is null || !CanDeleteAlbum)
        {
            IsDeleteAlbumConfirmationVisible = false;
            return;
        }

        IsDeleteAlbumConfirmationVisible = false;
        DeleteAlbumConfirmationMessage = "";
        var manifest = _currentManifest;
        var reviewer = _currentReviewerIdentity;

        try
        {
            IsBusy = true;
            Status = "Deleting album...";
            PrepareOpenAlbumForDeletion();
            var backend = await CreateFeedbackBackendAsync(manifest, CancellationToken.None);
            await ExecuteAlbumDeletionAsync(manifest, reviewer, backend, CancellationToken.None, showProgress: true);
        }
        catch (Exception ex) when (IsInfrastructureException(ex))
        {
            DiagnosticLogging.LogException(ex);
            Status = ex.Message;
            _failedDeletingAlbumManifest = manifest;
            ShowInfrastructureError("Album deletion failed", ex);
        }
        catch (Exception ex)
        {
            DiagnosticLogging.LogException(ex);
            Status = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void CancelAlbumDeletionProgress()
    {
        if (_activeDeletingAlbumManifest is null)
        {
            return;
        }

        CancelAlbumDeletionConfirmationMessage = "Stop trying to delete this album? Picshare will forget the deletion and consider the album deleted, even if some backend files remain.";
        IsCancelAlbumDeletionConfirmationVisible = true;
    }

    [RelayCommand]
    private void KeepAlbumDeletionRunning()
    {
        IsCancelAlbumDeletionConfirmationVisible = false;
        CancelAlbumDeletionConfirmationMessage = "";
    }

    [RelayCommand]
    private async Task ForceCancelAlbumDeletionAsync()
    {
        var manifest = _activeDeletingAlbumManifest;
        IsCancelAlbumDeletionConfirmationVisible = false;
        CancelAlbumDeletionConfirmationMessage = "";
        UpdateLongRunningOperation(
            _albumDeletionLongRunningOperationId,
            LongRunningOperationKind.AlbumDeletionCancellation,
            "Stopping album deletion",
            "Picshare will forget the deletion locally...",
            AlbumDeletionProgressValue,
            AlbumDeletionProgressMaximum);
        _albumDeletionCancellation?.Cancel();
        await ApplyAlbumDeletionStoppedAsync(manifest);
        IsAlbumDeletionProgressVisible = false;
        ClearLongRunningOperation(LongRunningOperationKind.AlbumDeletionCancellation);
        _activeDeletingAlbumManifest = null;
    }

    [RelayCommand]
    private async Task AcknowledgeInfrastructureErrorAsync()
    {
        IsInfrastructureErrorVisible = false;
        InfrastructureErrorMessage = "";

        var failedCreation = _failedPendingAlbumCreation;
        var failedDeletion = _failedDeletingAlbumManifest;
        _failedPendingAlbumCreation = null;
        _failedDeletingAlbumManifest = null;

        if (failedCreation is not null)
        {
            await CancelPendingAlbumCreationAsync(failedCreation);
            return;
        }

        if (failedDeletion is not null)
        {
            _albumDeletionCancellation?.Cancel();
            await ApplyAlbumDeletionStoppedAsync(failedDeletion);
            IsAlbumDeletionProgressVisible = false;
            _activeDeletingAlbumManifest = null;
        }
    }

    private async Task ApplyAlbumDeletionStoppedAsync(AlbumManifest? manifest)
    {
        if (manifest is not null)
        {
            _albumDeletionService.ForgetPendingDeletion(manifest.AlbumId);
            await CloseOpenedAlbumLocallyAsync(manifest);
        }
        else
        {
            ClearOpenedAlbumState();
        }

        Status = "Album deletion was stopped and the album is considered deleted.";
    }

    private void ShowInfrastructureError(string title, Exception exception)
    {
        InfrastructureErrorMessage = $"{title}: {exception.Message}";
        IsInfrastructureErrorVisible = true;
    }

    private static bool IsInfrastructureException(Exception exception)
    {
        return exception is IOException or UnauthorizedAccessException or HttpRequestException or TimeoutException ||
            exception is InvalidOperationException invalidOperation &&
            invalidOperation.Message.StartsWith("Google Drive request failed:", StringComparison.Ordinal);
    }

    [RelayCommand]
    private async Task ShowPreviousPhotoInCategoryAsync()
    {
        await MovePhotoViewerInCategoryAsync(-1);
    }

    [RelayCommand]
    private async Task ShowNextPhotoInCategoryAsync()
    {
        await MovePhotoViewerInCategoryAsync(1);
    }

    [RelayCommand]
    private void ClosePhotoViewer()
    {
        ClosePhotoProperties();
        CancelPhotoViewerLoad();
        _albumImageListLoader.ClearPriorityPhotos();
        _albumImageListLoader.ClearFullImageWarmup();
        ReleasePhotoViewerPriorityImages();
        SetPhotoViewerImageLease(null);
        SetPreviousRecentPhotoIconImageLease(null);
        _isPhotoViewerDuplicateStripNavigationActive = false;
        PhotoViewerRotationDegrees = 0;
        PhotoViewerTitle = "";
        PhotoViewerStatus = "";
        IsPhotoViewerVisible = false;
        UpdatePhotoViewerDuplicateStripVisibility();
    }

    [RelayCommand]
    private void TogglePhotoViewerActions()
    {
        IsPhotoViewerActionsVisible = !IsPhotoViewerActionsVisible;
        UpdatePhotoViewerDuplicateStripVisibility();
    }

    private void CancelPhotoViewerLoad()
    {
        CancelPhotoViewerResolutionLoad();
        _photoViewerFitImageLease?.Dispose();
        _photoViewerFitImageLease = null;
        _photoViewerZoomed = false;
        var cancellation = _photoViewerCancellation;
        _photoViewerCancellation = null;
        try
        {
            cancellation?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
        finally
        {
            cancellation?.Dispose();
        }
    }

    public async Task OpenPhotoViewerAsync(AlbumPhotoViewModel photo, bool updateRecentPhotos = true)
    {
        CancelPhotoViewerLoad();
        _albumImageListLoader.ClearPriorityPhotos();
        ReleasePhotoViewerPriorityImages();
        _isPhotoViewerDuplicateStripNavigationActive = false;
        _photoViewerCancellation = new CancellationTokenSource();
        var cancellation = _photoViewerCancellation;

        try
        {
            IsPhotoViewerVisible = true;
            SelectViewedPhoto(photo);
            if (updateRecentPhotos)
            {
                AddRecentPhoto(photo);
            }
            IsPhotoViewerActionsVisible = true;
            UpdatePhotoViewerDuplicateStripVisibility();
            PhotoViewerTitle = photo.FileName;
            PhotoViewerRotationDegrees = photo.RotationDegrees;
            PhotoViewerStatus = "Loading";
            SetPhotoViewerImageLease(null);

            var viewerImage = await LoadPhotoViewerOriginalWithFallbackAsync(photo, cancellation);

            if (ReferenceEquals(_photoViewerCancellation, cancellation))
            {
                SetPhotoViewerImageLease(viewerImage);
                PhotoViewerStatus = "";
                _ = LoadViewedPhotoDisplayImageAsync(photo, cancellation);
                _ = PreloadPhotoViewerDuplicatePhotosAsync(cancellation);
            }
            else
            {
                viewerImage.Dispose();
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            DiagnosticLogging.LogException(ex);
            if (ReferenceEquals(_photoViewerCancellation, cancellation))
            {
                PhotoViewerStatus = ex.Message;
            }
        }
    }

    private async Task<AlbumImageBitmapLease> LoadPhotoViewerOriginalWithFallbackAsync(
        AlbumPhotoViewModel photo,
        CancellationTokenSource cancellation)
    {
        var cacheFileName = GetFullPhotoCacheFileName(photo);
        try
        {
            return await _imageCache.LoadPhotoViewerBitmapAsync(
                photo.AlbumId,
                cacheFileName,
                photo.DownloadUrl,
                _imageHttpClient,
                AlbumImageCacheReadMode.Lookup,
                cachePriority: 2,
                photo.RotationDegrees,
                cancellation.Token);
        }
        catch (Exception ex) when (ex is FileNotFoundException or AlbumImageCacheEntryInvalidException)
        {
            DiagnosticLogging.LogException(ex);
            await TryShowPhotoViewerDetailedThumbnailFallbackAsync(photo, cacheFileName, cancellation);
        }

        return await _imageCache.LoadPhotoViewerBitmapAsync(
            photo.AlbumId,
            cacheFileName,
            photo.DownloadUrl,
            _imageHttpClient,
            AlbumImageCacheReadMode.Eager,
            cachePriority: 2,
            photo.RotationDegrees,
            cancellation.Token);
    }

    private async Task TryShowPhotoViewerDetailedThumbnailFallbackAsync(
        AlbumPhotoViewModel photo,
        string originalCacheFileName,
        CancellationTokenSource cancellation)
    {
        var (pixelWidth, pixelHeight) = _albumImageListLoader.GetDetailedThumbnailSize();
        AlbumImageBitmapLease? fallbackLease = null;
        try
        {
            var result = await _imageCache.LoadDetailedThumbnailBitmapAsync(
                photo.AlbumId,
                photo.PhotoId,
                originalCacheFileName,
                photo.DownloadUrl,
                _imageHttpClient,
                pixelWidth,
                pixelHeight,
                AlbumImageCacheReadMode.Lookup,
                AlbumImageCacheReadMode.Lookup,
                cancellation.Token);
            fallbackLease = result.Bitmap;

            if (TrySetPhotoViewerFallbackImage(photo, cancellation, fallbackLease, "Loading original"))
            {
                fallbackLease = null;
                return;
            }
        }
        catch (Exception ex) when (ex is FileNotFoundException or AlbumImageCacheEntryInvalidException)
        {
            DiagnosticLogging.LogException(ex);
        }
        finally
        {
            fallbackLease?.Dispose();
        }

        await TryShowPhotoViewerFastThumbnailFallbackAsync(photo, cancellation);
    }

    private async Task TryShowPhotoViewerFastThumbnailFallbackAsync(
        AlbumPhotoViewModel photo,
        CancellationTokenSource cancellation)
    {
        AlbumImageBitmapLease? fallbackLease = null;
        try
        {
            var result = await _imageCache.LoadFastThumbnailBitmapAsync(
                photo.AlbumId,
                photo.PhotoId,
                photo.ThumbnailDownloadUrl,
                _imageHttpClient,
                AlbumImageCacheReadMode.Lookup,
                cancellation.Token);
            fallbackLease = result.Bitmap;

            if (TrySetPhotoViewerFallbackImage(photo, cancellation, fallbackLease, "Loading original"))
            {
                fallbackLease = null;
            }
        }
        catch (Exception ex) when (ex is FileNotFoundException or AlbumImageCacheEntryInvalidException)
        {
            DiagnosticLogging.LogException(ex);
        }
        finally
        {
            fallbackLease?.Dispose();
        }
    }

    private bool TrySetPhotoViewerFallbackImage(
        AlbumPhotoViewModel photo,
        CancellationTokenSource cancellation,
        AlbumImageBitmapLease fallbackLease,
        string status)
    {
        if (!ReferenceEquals(_photoViewerCancellation, cancellation) ||
            !ReferenceEquals(_selectedViewedPhoto, photo) ||
            PhotoViewerImage is not null)
        {
            return false;
        }

        SetPhotoViewerImageLease(fallbackLease);
        PhotoViewerStatus = status;
        return true;
    }

    [RelayCommand]
    public async Task OpenRecentPhotoAsync(RecentPhotoViewModel recentPhoto)
    {
        var photo = ResolveRecentPhoto(recentPhoto);
        if (photo is null)
        {
            RemoveRecentPhoto(recentPhoto);
            Status = "The recent photo is no longer available.";
            return;
        }

        await OpenPhotoViewerAsync(photo, updateRecentPhotos: false);
        _ = AddRecentPhotoAfterCurrentUiTurnAsync(photo);
    }

    [RelayCommand(CanExecute = nameof(CanOpenPreviousRecentPhoto))]
    private async Task OpenPreviousRecentPhotoAsync()
    {
        if (RecentPhotos.Count <= 1)
        {
            return;
        }

        await OpenRecentPhotoAsync(RecentPhotos[1]);
    }

    [RelayCommand(CanExecute = nameof(CanSetCurrentPhotoBookmark))]
    private async Task SetCurrentPhotoBookmarkAsync()
    {
        if (_selectedViewedPhoto is null)
        {
            return;
        }

        await SetBookmarkAsync(_selectedViewedPhoto);
    }

    [RelayCommand(CanExecute = nameof(CanSetSelectedPhotoBookmark))]
    private async Task SetSelectedPhotoBookmarkAsync()
    {
        var photo = GetSelectedPhotos().SingleOrDefault();
        if (photo is null)
        {
            return;
        }

        await SetBookmarkAsync(photo);
    }

    [RelayCommand(CanExecute = nameof(CanOpenBookmarkedPhoto))]
    private async Task OpenBookmarkedPhotoAsync()
    {
        var photo = ResolveBookmarkedPhoto();
        if (photo is null)
        {
            NotifyBookmarkStateChanged();
            return;
        }

        await OpenPhotoViewerAsync(photo);
    }

    public string CurrentPhotoDownloadFileName => _selectedViewedPhoto is { } photo
        ? GetSafeDownloadFileName(photo)
        : "photo";

    public string SelectedPhotosArchiveFileName => GetSafeArchiveFileName($"{CurrentAlbumTitle}_selected.zip");

    public string GetAlbumCategoryArchiveFileName(AlbumDownloadCategoryViewModel category)
    {
        return GetSafeArchiveFileName($"{CurrentAlbumTitle}_{category.CategoryName}.zip");
    }

    public async Task DownloadCurrentPhotoAsync(string destinationFilePath)
    {
        if (string.IsNullOrWhiteSpace(destinationFilePath))
        {
            Status = "Choose a destination file.";
            return;
        }

        await CopyCurrentOriginalPhotoAsync(destinationFilePath, "Downloaded");
    }

    [RelayCommand]
    private void CancelGoogleAuthorization()
    {
        _pendingGoogleAuthorizationManifest = null;
        _pendingGoogleAuthorizationLink = null;
        IsGoogleAuthorizationRequired = false;
        GoogleAuthorizationMessage = "";
        Status = "Google authorization cancelled.";
    }

    [RelayCommand]
    private void ClearGoogleAuthorization()
    {
        _googleSignInCancellation?.Cancel();
        _tokenStore.Clear();
        _googleTokenSet = null;
        _googleOtherContactSearchWarmedUp = false;
        IsGoogleSignedIn = false;
        Status = "Google authorization cleared.";
    }

    [RelayCommand]
    private void ShowSettingsPanel()
    {
        MainTabIndex = 2;
        IsSettingsPanelVisible = false;
    }

    [RelayCommand]
    private void CloseSettingsPanel()
    {
        SaveLocalUserSettings();
        IsSettingsPanelVisible = false;
    }

    [RelayCommand]
    private async Task ClearImageCacheAsync()
    {
        var photos = Photos.ToList();
        var visiblePhotoIndices = _albumImageListLoader.GetListViewportIndicesSnapshot();
        var albumId = _currentManifest?.AlbumId;
        try
        {
            IsBusy = true;
            _visibleAlbumPhotoViewport.Clear();
            await _albumImageListLoader.ClearAndWaitAsync();
            foreach (var photo in photos)
            {
                photo.StopViewportLoad();
            }

            ClosePhotoViewer();
            await _imageCache.ClearAsync();
            Status = "Image cache cleared.";
        }
        catch (Exception ex)
        {
            DiagnosticLogging.LogException(ex);
            Status = ex.Message;
        }
        finally
        {
            if (photos.Count > 0 &&
                string.Equals(_currentManifest?.AlbumId, albumId, StringComparison.Ordinal) &&
                Photos.SequenceEqual(photos))
            {
                _albumImageListLoader.SetPhotos(photos, GetMaximumParallelism());
                _albumImageListLoader.RestoreViewportIndices(visiblePhotoIndices);
                var visiblePhotos = _albumImageListLoader.GetListViewportPhotosSnapshot();
                foreach (var photo in visiblePhotos)
                {
                    _visibleAlbumPhotoViewport.Add(photo);
                }
            }

            IsBusy = false;
        }
    }

    [RelayCommand]
    private void AddGoogleAlbumShareEmail()
    {
        AddSharedGoogleAccount(GoogleAlbumShareEmail);
        GoogleAlbumShareEmail = "";
    }

    public void AddGoogleAlbumShareSuggestion(GoogleContactSuggestionViewModel suggestion)
    {
        AddSharedGoogleAccount(suggestion.EmailAddress);
    }

    public void RemoveSharedGoogleAccount(SharedGoogleAccountViewModel account)
    {
        SharedGoogleAccounts.Remove(account);
    }

    [RelayCommand]
    private async Task SearchGoogleContactsAsync()
    {
        GoogleContactSuggestions.Clear();
        OnPropertyChanged(nameof(HasGoogleContactSuggestions));

        if (string.IsNullOrWhiteSpace(GoogleContactSearchText))
        {
            GoogleContactSearchStatus = "Enter a name or email prefix.";
            return;
        }

        if (_googleTokenSet is null)
        {
            GoogleContactSearchStatus = "Sign in with Google before searching previously used email addresses.";
            return;
        }

        if (!HasGoogleScope(_googleTokenSet, GooglePeopleRestClient.OtherContactsReadOnlyScope))
        {
            GoogleContactSearchStatus = "Searching previously used email addresses needs Google Other Contacts access. Sign out and sign in again to grant this permission.";
            return;
        }

        try
        {
            GoogleContactSearchStatus = "Searching previously used email addresses...";
            var accessToken = await GetGoogleAccessTokenAsync(CancellationToken.None);
            var client = new GooglePeopleRestClient(accessToken);
            if (!_googleOtherContactSearchWarmedUp)
            {
                GoogleContactSearchStatus = "Preparing email address search...";
                await client.WarmupOtherContactSearchAsync(CancellationToken.None);
                _googleOtherContactSearchWarmedUp = true;
            }

            GoogleContactSearchStatus = "Searching previously used email addresses...";
            var results = await client.SearchOtherContactsAsync(GoogleContactSearchText, 10, CancellationToken.None);
            foreach (var result in results)
            {
                GoogleContactSuggestions.Add(new GoogleContactSuggestionViewModel(result.DisplayName, result.EmailAddress));
            }

            OnPropertyChanged(nameof(HasGoogleContactSuggestions));
            GoogleContactSearchStatus = GoogleContactSuggestions.Count == 0
                ? "No matching previously used email addresses found in Google Other Contacts."
                : "";
        }
        catch (Exception ex)
        {
            DiagnosticLogging.LogException(ex);
            GoogleContactSearchStatus = ex.Message;
        }
    }

    [RelayCommand]
    private async Task CreateAlbumAsync()
    {
        await CreateAlbumCoreAsync(clearExistingDestination: false, requirePublicGoogleAlbumConfirmation: true);
    }

    [RelayCommand]
    private void CancelPublicGoogleAlbum()
    {
        IsPublicGoogleAlbumConfirmationVisible = false;
        PublicGoogleAlbumConfirmationMessage = "";
        Status = "Album creation cancelled.";
    }

    [RelayCommand]
    private async Task ConfirmPublicGoogleAlbumAsync()
    {
        IsPublicGoogleAlbumConfirmationVisible = false;
        PublicGoogleAlbumConfirmationMessage = "";
        await CreateAlbumCoreAsync(clearExistingDestination: false, requirePublicGoogleAlbumConfirmation: false);
    }

    [RelayCommand]
    private void CancelClearAlbumDestination()
    {
        IsClearAlbumDestinationConfirmationVisible = false;
        ClearAlbumDestinationConfirmationMessage = "";
        Status = "Album creation cancelled.";
    }

    [RelayCommand]
    private async Task ConfirmClearAlbumDestinationAsync()
    {
        IsClearAlbumDestinationConfirmationVisible = false;
        ClearAlbumDestinationConfirmationMessage = "";
        await CreateAlbumCoreAsync(clearExistingDestination: true, requirePublicGoogleAlbumConfirmation: false);
    }

    private async Task CreateAlbumCoreAsync(bool clearExistingDestination, bool requirePublicGoogleAlbumConfirmation)
    {
        if (IsBusy)
        {
            return;
        }

        if (SelectedAlbumType is null)
        {
            Status = "Choose the album type before creating the album.";
            return;
        }

        if (SelectedAlbumType.Id == LocalToGoogleDriveAlbumTypeId && !IsGoogleSignedIn)
        {
            Status = "Sign in with Google before creating the album.";
            return;
        }

        if (SelectedAlbumType.Id == LocalToGoogleDriveAlbumTypeId && !IsDriveFolderSelected)
        {
            Status = "Select a Google Drive destination folder before creating the album.";
            return;
        }

        if (SelectedAlbumType.Id == LocalToGoogleDriveAlbumTypeId &&
            !IsGoogleAlbumPublic &&
            SharedGoogleAccounts.Count == 0)
        {
            Status = "Add at least one Google account or make the album public.";
            return;
        }

        if (requirePublicGoogleAlbumConfirmation &&
            SelectedAlbumType.Id == LocalToGoogleDriveAlbumTypeId &&
            IsGoogleAlbumPublic)
        {
            PublicGoogleAlbumConfirmationMessage =
                "This will make the album directory accessible to any Google user who has the Picshare link. Continue?";
            IsPublicGoogleAlbumConfirmationVisible = true;
            return;
        }

        if (SelectedAlbumType.Id == LocalAlbumTypeId && !IsLocalAlbumDestinationSelected)
        {
            Status = "Select a local destination folder before creating the album.";
            return;
        }

        if (SelectedAlbumType.Id == LocalAlbumTypeId && CreateLocalReviewerIdentity() is null)
        {
            Status = "Set an anonymous reviewer name in settings before creating a local album.";
            MainTabIndex = 2;
            return;
        }

        try
        {
            IsBusy = true;
            var title = string.IsNullOrWhiteSpace(AlbumTitle) ? "Picshare album" : AlbumTitle.Trim();
            if (!clearExistingDestination)
            {
                Status = "Checking album destination...";
                var inspection = await _albumCreationService.InspectDestinationAsync(
                    SelectedAlbumType.Id,
                    title,
                    string.IsNullOrWhiteSpace(ParentDriveFolderId) ? null : ParentDriveFolderId.Trim(),
                    LocalAlbumDestinationPath,
                    GetGoogleAccessTokenAsync,
                    CancellationToken.None);
                if (inspection.HasItems)
                {
                    ClearAlbumDestinationConfirmationMessage =
                        $"The destination album folder \"{inspection.DisplayName}\" already exists. Delete it and start the upload in a new folder?";
                    IsClearAlbumDestinationConfirmationVisible = true;
                    return;
                }
            }
            else
            {
                Status = "Deleting existing album destination...";
                await _albumCreationService.ClearDestinationAsync(
                    SelectedAlbumType.Id,
                    title,
                    string.IsNullOrWhiteSpace(ParentDriveFolderId) ? null : ParentDriveFolderId.Trim(),
                    LocalAlbumDestinationPath,
                    GetGoogleAccessTokenAsync,
                    GetMaximumParallelism(),
                    CancellationToken.None);
            }

            _albumImageListLoader.Clear();
            _visibleAlbumPhotoViewport.Clear();
            ReleaseAlbumPhotoImages();
            Photos.Clear();
            ShareLink = "";
            DriveFolderLink = "";

            _albumCreationCancellation?.Cancel();
            _albumCreationCancellation?.Dispose();
            _albumCreationCancellation = new CancellationTokenSource();
            var cancellation = _albumCreationCancellation;
            IsAlbumCreationProgressVisible = true;
            AlbumCreationProgressValue = 0;
            AlbumCreationProgressMaximum = Math.Max(1, AlbumPhotos.Count + 3);
            AlbumCreationProgressWarning = "";
            Status = "Reading photo capture times...";
            await using var longRunningOperation = await BeginLongRunningOperationAsync(
                LongRunningOperationKind.AlbumCreation,
                "Creating Picshare album",
                Status,
                AlbumCreationProgressValue,
                AlbumCreationProgressMaximum,
                cancellation.Token);
            _activePendingAlbumCreation = await _albumCreationService.CreatePendingCreationAsync(
                SelectedAlbumType.Id,
                title,
                Math.Max(0, TargetNicePhotoCount),
                string.IsNullOrWhiteSpace(ParentDriveFolderId) ? null : ParentDriveFolderId.Trim(),
                LocalAlbumDestinationPath,
                CreateGoogleAlbumShareSettings(),
                SelectedAlbumType.Id == LocalAlbumTypeId
                    ? CreateLocalReviewerIdentity()!
                    : CreateGoogleReviewerIdentity(_googleTokenSet!),
                AlbumPhotos.Select(photo => photo.Source).ToList(),
                cancellation.Token);

            Status = SelectedAlbumType.Id == LocalAlbumTypeId
                ? "Creating local album..."
                : "Uploading selected local photos to Google Drive...";
            var result = await ResumePendingAlbumCreationCoreAsync(_activePendingAlbumCreation, cancellation.Token);
            await CompleteAlbumCreationAsync(result);
        }
        catch (OperationCanceledException)
        {
            Status = "Album creation cancellation requested.";
            if (_activePendingAlbumCreation is not null)
            {
                await using var cancellationOperation = await BeginLongRunningOperationAsync(
                    LongRunningOperationKind.AlbumCreationCancellation,
                    "Cancelling album creation",
                    "Cleaning up uploaded album data...",
                    AlbumCreationProgressValue,
                    AlbumCreationProgressMaximum,
                    CancellationToken.None);
                await CancelPendingAlbumCreationAsync(_activePendingAlbumCreation);
            }
        }
        catch (Exception ex) when (IsInfrastructureException(ex))
        {
            DiagnosticLogging.LogException(ex);
            Status = ex.Message;
            _failedPendingAlbumCreation = _activePendingAlbumCreation;
            ShowInfrastructureError("Album creation failed", ex);
        }
        catch (Exception ex)
        {
            DiagnosticLogging.LogException(ex);
            Status = ex.Message;
        }
        finally
        {
            _albumCreationCancellation?.Dispose();
            _albumCreationCancellation = null;
            _activePendingAlbumCreation = null;
            IsAlbumCreationProgressVisible = false;
            AlbumCreationProgressWarning = "";
            ClearLongRunningOperation(LongRunningOperationKind.AlbumCreation);
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void CancelAlbumCreationProgress()
    {
        UpdateLongRunningOperation(
            _albumCreationLongRunningOperationId,
            LongRunningOperationKind.AlbumCreationCancellation,
            "Cancelling album creation",
            "Cleaning up uploaded album data...",
            AlbumCreationProgressValue,
            AlbumCreationProgressMaximum);
        _albumCreationCancellation?.Cancel();
    }

    private async Task ResumePendingAlbumCreationAsync()
    {
        var pendingCreation = await _albumCreationService.LoadPendingCreationAsync(CancellationToken.None);
        if (pendingCreation is null)
        {
            return;
        }

        try
        {
            IsBusy = true;
            IsAlbumCreationProgressVisible = true;
            AlbumCreationProgressWarning = "";
            _activePendingAlbumCreation = pendingCreation;
            _albumCreationCancellation?.Cancel();
            _albumCreationCancellation?.Dispose();
            _albumCreationCancellation = new CancellationTokenSource();
            Status = "Resuming album creation...";
            await using var longRunningOperation = await BeginLongRunningOperationAsync(
                LongRunningOperationKind.AlbumCreation,
                "Creating Picshare album",
                Status,
                AlbumCreationProgressValue,
                AlbumCreationProgressMaximum,
                _albumCreationCancellation.Token);
            var result = await ResumePendingAlbumCreationCoreAsync(pendingCreation, _albumCreationCancellation.Token);
            await CompleteAlbumCreationAsync(result);
        }
        catch (OperationCanceledException)
        {
            if (_activePendingAlbumCreation is not null)
            {
                await using var cancellationOperation = await BeginLongRunningOperationAsync(
                    LongRunningOperationKind.AlbumCreationCancellation,
                    "Cancelling album creation",
                    "Cleaning up uploaded album data...",
                    AlbumCreationProgressValue,
                    AlbumCreationProgressMaximum,
                    CancellationToken.None);
                await CancelPendingAlbumCreationAsync(_activePendingAlbumCreation);
            }
        }
        catch (Exception ex) when (IsInfrastructureException(ex))
        {
            DiagnosticLogging.LogException(ex);
            Status = ex.Message;
            _failedPendingAlbumCreation = _activePendingAlbumCreation;
            ShowInfrastructureError("Album creation failed", ex);
        }
        catch (Exception ex)
        {
            DiagnosticLogging.LogException(ex);
            Status = ex.Message;
        }
        finally
        {
            _albumCreationCancellation?.Dispose();
            _albumCreationCancellation = null;
            _activePendingAlbumCreation = null;
            IsAlbumCreationProgressVisible = false;
            AlbumCreationProgressWarning = "";
            ClearLongRunningOperation(LongRunningOperationKind.AlbumCreation);
            IsBusy = false;
        }
    }

    private async Task<AlbumCreationResumeResult> ResumePendingAlbumCreationCoreAsync(
        PendingAlbumCreation pendingCreation,
        CancellationToken cancellationToken)
    {
        var progress = new Progress<AlbumCreationProgress>(progress =>
        {
            AlbumCreationProgressMessage = progress.Message;
            AlbumCreationProgressWarning = progress.Warning;
            AlbumCreationProgressValue = progress.Value;
            AlbumCreationProgressMaximum = Math.Max(1, progress.Maximum);
            Status = progress.Message;
        });

        return await _albumCreationService.ResumeAsync(
            pendingCreation,
            GetGoogleAccessTokenAsync,
            progress,
            GetMaximumParallelism(),
            cancellationToken);
    }

    private async Task CompleteAlbumCreationAsync(AlbumCreationResumeResult result)
    {
        ShareLink = result.PicshareLink;
        DriveFolderLink = result.AlbumLocation;
        Status = $"Album created with {result.Manifest.Photos.Count} photo(s).";
        await LoadAlbumAsync(result.Manifest, CancellationToken.None, preferLocalFeedback: true, syncImmediately: true);
        SaveOpenedAlbumReference(result.Manifest, result.PicshareLink);
        OpenAlbumLink = "";
        MainTabIndex = 1;
    }

    private async Task CancelPendingAlbumCreationAsync(PendingAlbumCreation pendingCreation)
    {
        Status = "Cancelling album creation...";
        var manifest = _albumCreationService.CreateDeletionManifest(pendingCreation);
        _albumCreationService.ForgetPendingCreation(pendingCreation.AlbumId);
        if (manifest is null)
        {
            Status = "Album creation cancelled.";
            return;
        }

        try
        {
            IsAlbumCreationProgressVisible = false;
            var backend = await CreateFeedbackBackendAsync(manifest, CancellationToken.None);
            await ExecuteAlbumDeletionAsync(manifest, pendingCreation.Author, backend, CancellationToken.None, showProgress: true);
            Status = "Album creation cancelled and created storage was deleted.";
        }
        catch (OperationCanceledException)
        {
            Status = "Album deletion was stopped and the album is considered deleted.";
        }
        catch (Exception ex) when (IsInfrastructureException(ex))
        {
            DiagnosticLogging.LogException(ex);
            Status = ex.Message;
            _failedDeletingAlbumManifest = manifest;
            ShowInfrastructureError("Album deletion failed", ex);
        }
        catch (Exception ex)
        {
            DiagnosticLogging.LogException(ex);
            Status = $"Album creation was cancelled. Deletion will continue later: {ex.Message}";
        }
    }

    public async Task SignInGoogleAsync(Func<Uri, Task> launchBrowserAsync, bool loadDriveFoldersAfterSignIn = false)
    {
        if (IsGoogleSignInPending)
        {
            return;
        }

        var clientId = _settingsProvider.GoogleOAuthClientId;
        if (string.IsNullOrWhiteSpace(clientId))
        {
            Status = _settingsProvider.MissingGoogleOAuthClientIdMessage;
            return;
        }

        var previousTokenSet = _googleTokenSet;
        var wasGoogleSignedIn = IsGoogleSignedIn;

        try
        {
            _googleSignInCancellation?.Cancel();
            _googleSignInCancellation?.Dispose();
            _googleSignInCancellation = new CancellationTokenSource(TimeSpan.FromMinutes(5));

            IsGoogleSignInPending = true;
            IsGoogleSignedIn = false;
            GoogleSignInUrl = "";
            GoogleSignInMessage = "Complete Google sign-in in your browser. This window will update automatically.";
            Status = "Waiting for Google sign-in in the browser...";

            var signedInToken = await _oauthClient.SignInWithLoopbackAsync(
                clientId.Trim(),
                _settingsProvider.GoogleOAuthClientSecret,
                async launch =>
                {
                    GoogleSignInUrl = launch.AuthorizationUrl.ToString();
                    await launchBrowserAsync(launch.AuthorizationUrl);
                },
                _googleSignInCancellation.Token);
            _googleTokenSet = await PrepareGoogleTokenAsync(signedInToken, _googleSignInCancellation.Token);
            _tokenStore.Save(_googleTokenSet);
            IsGoogleSignedIn = true;
            OnPropertyChanged(nameof(GoogleConnectionStatus));
            IsGoogleAuthorizationRequired = false;
            GoogleAuthorizationMessage = "";

            if (_pendingGoogleAuthorizationLink is { } pendingLink)
            {
                _pendingGoogleAuthorizationLink = null;
                await OpenAlbumFromLinkAsync(pendingLink, saveHistory: true, showBusy: true);
            }
            else if (_pendingGoogleAuthorizationManifest is not null)
            {
                await CompletePendingGoogleAuthorizedAlbumOpenAsync();
            }
            else
            {
                Status = "Google Drive is connected.";
            }

            if (loadDriveFoldersAfterSignIn)
            {
                await LoadDriveFoldersAsync();
            }
        }
        catch (OperationCanceledException)
        {
            _googleTokenSet = previousTokenSet;
            IsGoogleSignedIn = wasGoogleSignedIn && previousTokenSet is not null;
            Status = "Google sign-in timed out or was cancelled.";
        }
        catch (Exception ex)
        {
            DiagnosticLogging.LogException(ex);
            _googleTokenSet = previousTokenSet;
            IsGoogleSignedIn = wasGoogleSignedIn && previousTokenSet is not null;
            Status = ex.Message;
        }
        finally
        {
            IsGoogleSignInPending = false;
            _googleSignInCancellation?.Dispose();
            _googleSignInCancellation = null;
        }
    }

    [RelayCommand]
    private void CancelGoogleSignIn()
    {
        _googleSignInCancellation?.Cancel();
    }

    [RelayCommand]
    private async Task LoadDriveFoldersAsync()
    {
        if (!IsGoogleSignedIn)
        {
            Status = "Sign in with Google before choosing a Drive folder.";
            return;
        }

        try
        {
            IsCreateDriveFolderDialogVisible = false;
            IsDriveFolderPickerVisible = true;
            _driveFolderPath.Clear();
            _driveFolderPath.Add(new DriveFolderLocation("root", "My Drive", true));
            await OpenDriveFolderAsync(_driveFolderPath[0]);
        }
        catch (Exception ex)
        {
            DiagnosticLogging.LogException(ex);
            Status = ex.Message;
        }
    }

    [RelayCommand]
    private async Task LoadMoreDriveItemsAsync()
    {
        if (!IsDriveFolderPickerVisible || !HasMoreDriveItems)
        {
            return;
        }

        await LoadDriveItemsPageAsync(clearExisting: false);
    }

    public async Task OpenDriveItemAsync(DriveItemViewModel item)
    {
        if (!item.IsFolder)
        {
            Status = "Files are shown for context but cannot be selected.";
            return;
        }

        await OpenDriveFolderAsync(new DriveFolderLocation(item.Id, item.Name, item.CanAddChildren));
    }

    [RelayCommand]
    private async Task GoToParentDriveFolderAsync()
    {
        if (_driveFolderPath.Count <= 1)
        {
            return;
        }

        _driveFolderPath.RemoveAt(_driveFolderPath.Count - 1);
        await OpenDriveFolderAsync(_driveFolderPath[^1], addToPath: false);
    }

    [RelayCommand]
    private void ShowCreateDriveFolderDialog()
    {
        if (!CurrentDriveFolderCanBeUsed)
        {
            Status = "You do not have permission to create a folder here.";
            return;
        }

        NewDriveFolderName = "";
        IsCreateDriveFolderDialogVisible = true;
    }

    [RelayCommand]
    private void CancelCreateDriveFolder()
    {
        NewDriveFolderName = "";
        IsCreateDriveFolderDialogVisible = false;
    }

    [RelayCommand]
    private async Task CreateDriveFolderAsync()
    {
        if (!IsGoogleSignedIn)
        {
            Status = "Sign in with Google before creating a Drive folder.";
            return;
        }

        if (!CurrentDriveFolderCanBeUsed)
        {
            Status = "You do not have permission to create a folder here.";
            return;
        }

        var folderName = NewDriveFolderName.Trim();
        if (string.IsNullOrWhiteSpace(folderName))
        {
            Status = "Enter a folder name.";
            return;
        }

        try
        {
            IsBusy = true;
            Status = $"Creating Drive folder {folderName}...";

            var accessToken = await GetGoogleAccessTokenAsync(CancellationToken.None);
            var client = new GoogleDriveRestClient(accessToken);
            var parentFolderId = string.IsNullOrWhiteSpace(CurrentDriveFolderId) ? "root" : CurrentDriveFolderId;
            var folder = await client.CreateFolderAsync(folderName, parentFolderId, CancellationToken.None);
            var folderViewModel = new DriveItemViewModel(
                folder.Id,
                folder.Name,
                "application/vnd.google-apps.folder",
                true);

            DriveItems.Insert(0, folderViewModel);
            NewDriveFolderName = "";
            IsCreateDriveFolderDialogVisible = false;
            Status = $"Created Drive folder {folder.Name}.";
        }
        catch (Exception ex)
        {
            DiagnosticLogging.LogException(ex);
            Status = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void UseCurrentDriveFolder()
    {
        if (!CurrentDriveFolderCanBeUsed)
        {
            Status = "You do not have permission to use this folder as an album destination.";
            return;
        }

        ParentDriveFolderId = CurrentDriveFolderId == "root" ? "" : CurrentDriveFolderId;
        SelectedDriveFolderName = string.Join(" / ", _driveFolderPath.Select(folder => folder.Name));
        IsDriveFolderSelected = true;
        IsDriveFolderPickerVisible = false;
        IsCreateDriveFolderDialogVisible = false;
        Status = $"Album destination set to {SelectedDriveFolderName}.";
    }

    [RelayCommand]
    private void CancelDriveFolderPicker()
    {
        IsDriveFolderPickerVisible = false;
        IsCreateDriveFolderDialogVisible = false;
        DriveItems.Clear();
        _driveNextPageToken = null;
        OnPropertyChanged(nameof(HasMoreDriveItems));
        Status = "Drive folder selection cancelled.";
    }

    public void SetLocalAlbumDestination(IStorageFolder folder)
    {
        var localPath = folder.TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(localPath))
        {
            Status = "The selected destination must be a local filesystem folder.";
            return;
        }

        LocalAlbumDestinationPath = Path.GetFullPath(localPath);
        SelectedLocalAlbumDestinationName = LocalAlbumDestinationPath;
        IsLocalAlbumDestinationSelected = true;
        Status = $"Local album destination set to {SelectedLocalAlbumDestinationName}.";
    }

    public void SetPictureDefaultDownloadDirectory(IStorageFolder folder)
    {
        SetDefaultDownloadDirectory(folder, value => PictureDefaultDownloadDirectoryPath = value, "Picture default download directory");
    }

    public void SetUncategorizedDefaultDownloadDirectory(IStorageFolder folder)
    {
        SetDefaultDownloadDirectory(folder, value => UncategorizedDefaultDownloadDirectoryPath = value, "Todo default download directory");
    }

    public void SetNiceDefaultDownloadDirectory(IStorageFolder folder)
    {
        SetDefaultDownloadDirectory(folder, value => NiceDefaultDownloadDirectoryPath = value, "Nice default download directory");
    }

    public void SetOkDefaultDownloadDirectory(IStorageFolder folder)
    {
        SetDefaultDownloadDirectory(folder, value => OkDefaultDownloadDirectoryPath = value, "Okay default download directory");
    }

    public void SetTrashDefaultDownloadDirectory(IStorageFolder folder)
    {
        SetDefaultDownloadDirectory(folder, value => TrashDefaultDownloadDirectoryPath = value, "Trash default download directory");
    }

    [RelayCommand]
    private void SetPictureDefaultDownloadDirectoryToDefault()
    {
        SetDefaultDownloadDirectory(value => PictureDefaultDownloadDirectoryPath = value, "Picture default download directory");
    }

    [RelayCommand]
    private void SetUncategorizedDefaultDownloadDirectoryToDefault()
    {
        SetDefaultDownloadDirectory(value => UncategorizedDefaultDownloadDirectoryPath = value, "Todo default download directory");
    }

    [RelayCommand]
    private void SetNiceDefaultDownloadDirectoryToDefault()
    {
        SetDefaultDownloadDirectory(value => NiceDefaultDownloadDirectoryPath = value, "Nice default download directory");
    }

    [RelayCommand]
    private void SetOkDefaultDownloadDirectoryToDefault()
    {
        SetDefaultDownloadDirectory(value => OkDefaultDownloadDirectoryPath = value, "Okay default download directory");
    }

    [RelayCommand]
    private void SetTrashDefaultDownloadDirectoryToDefault()
    {
        SetDefaultDownloadDirectory(value => TrashDefaultDownloadDirectoryPath = value, "Trash default download directory");
    }

    private async Task OpenDriveFolderAsync(DriveFolderLocation folder, bool addToPath = true)
    {
        if (addToPath && (_driveFolderPath.Count == 0 || _driveFolderPath[^1].Id != folder.Id))
        {
            _driveFolderPath.Add(folder);
        }

        CurrentDriveFolderId = folder.Id;
        CurrentDriveFolderCanBeUsed = folder.CanAddChildren;
        CurrentDriveFolderName = string.Join(" / ", _driveFolderPath.Select(location => location.Name));
        NewDriveFolderName = "";
        await LoadDriveItemsPageAsync(clearExisting: true);
    }

    private async Task LoadDriveItemsPageAsync(bool clearExisting)
    {
        try
        {
            IsBusy = true;

            if (clearExisting)
            {
                DriveItems.Clear();
                _driveNextPageToken = null;
                OnPropertyChanged(nameof(HasMoreDriveItems));
            }

            var accessToken = await GetGoogleAccessTokenAsync(CancellationToken.None);
            var client = new GoogleDriveRestClient(accessToken);
            var page = await client.ListChildrenAsync(CurrentDriveFolderId, _driveNextPageToken, 100, CancellationToken.None);

            foreach (var item in page.Files)
            {
                DriveItems.Add(new DriveItemViewModel(item));
            }

            _driveNextPageToken = page.NextPageToken;
            OnPropertyChanged(nameof(HasMoreDriveItems));
            Status = $"Loaded {DriveItems.Count} Drive item(s).";
        }
        catch (Exception ex)
        {
            DiagnosticLogging.LogException(ex);
            Status = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void SetFolderDateImportFolders(IEnumerable<IStorageFolder> folders)
    {
        _folderDateImportFolders.Clear();
        _folderDateImportFolders.AddRange(folders);
        FolderDateImportSourceText = string.Join(Environment.NewLine, _folderDateImportFolders.Select(folder =>
            folder.TryGetLocalPath() ?? folder.Path.ToString()));
        IsFolderDateImportVisible = _folderDateImportFolders.Count > 0;
        ImportCandidates.Clear();
        RefreshImportCandidateRows();
        OnPropertyChanged(nameof(IsImportCandidatesVisible));
        Status = "Choose a date and scan the selected folders.";
    }

    public void CloseFolderDateImport()
    {
        IsFolderDateImportVisible = false;
        FolderDateImportSourceText = "";
        _folderDateImportFolders.Clear();
        ImportCandidates.Clear();
        RefreshImportCandidateRows();
        OnPropertyChanged(nameof(IsImportCandidatesVisible));
    }

    [RelayCommand]
    private void CancelFolderDateImport()
    {
        CloseFolderDateImport();
        Status = "Folder/date import cancelled.";
    }

    [RelayCommand]
    private async Task ScanFolderDateImportAsync()
    {
        try
        {
            if (_folderDateImportFolders.Count == 0)
            {
                Status = "Choose one or more folders before scanning.";
                return;
            }

            IsBusy = true;
            Status = "Scanning photos...";

            var importDate = DateOnly.FromDateTime((ImportDate ?? DateTimeOffset.Now).Date);
            var photos = await _photoScanner.FindPhotosAsync(_folderDateImportFolders, importDate, CancellationToken.None);
            var existingSortKeys = AlbumPhotos
                .Select(photo => photo.Source.SortKey)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            ImportCandidates.Clear();
            foreach (var photo in photos)
            {
                if (existingSortKeys.Contains(photo.SortKey))
                {
                    continue;
                }

                var photoViewModel = new AlbumPhotoSourceViewModel(photo);
                ImportCandidates.Add(photoViewModel);
            }

            RefreshImportCandidateRows();
            OnPropertyChanged(nameof(IsImportCandidatesVisible));
            Status = $"Found {ImportCandidates.Count} photo(s) for {importDate:yyyy-MM-dd}.";
        }
        catch (Exception ex)
        {
            DiagnosticLogging.LogException(ex);
            Status = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void AddManualPhotoFiles(IEnumerable<IStorageFile> files)
    {
        var added = 0;
        var existingSortKeys = AlbumPhotos
            .Select(photo => photo.Source.SortKey)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            var localPath = file.TryGetLocalPath();
            var key = !string.IsNullOrWhiteSpace(localPath)
                ? Path.GetFullPath(localPath)
                : file.Path.AbsoluteUri;

            if (!existingSortKeys.Add(key))
            {
                continue;
            }

            var photoViewModel = new AlbumPhotoSourceViewModel(new PhotoUploadSource(
                file.Name,
                key,
                async () => await file.OpenReadAsync(),
                string.IsNullOrWhiteSpace(localPath) ? null : Path.GetFullPath(localPath)));
            AlbumPhotos.Add(photoViewModel);
            added++;
        }

        RefreshAlbumPhotoRows();
        CloseFolderDateImport();
        Status = $"Added {added} photo(s) to the album.";
    }

    [RelayCommand]
    private void AddAllImportCandidates()
    {
        AddImportCandidates(ImportCandidates);
    }

    [RelayCommand]
    private void ClearImportCandidates()
    {
        ImportCandidates.Clear();
        RefreshImportCandidateRows();
        OnPropertyChanged(nameof(IsImportCandidatesVisible));
    }

    public void AddImportCandidates(IEnumerable<AlbumPhotoSourceViewModel> candidates)
    {
        var added = 0;
        var existingSortKeys = AlbumPhotos
            .Select(photo => photo.Source.SortKey)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var candidate in candidates.ToList())
        {
            if (!existingSortKeys.Add(candidate.Source.SortKey))
            {
                continue;
            }

            candidate.IsSelected = false;
            AlbumPhotos.Add(candidate);
            added++;
        }

        RefreshAlbumPhotoRows();
        CloseFolderDateImport();
        Status = $"Added {added} photo(s) to the album.";
    }

    public void RemoveAlbumPhotos(IEnumerable<AlbumPhotoSourceViewModel> photos)
    {
        var removed = 0;
        foreach (var photo in photos.ToList())
        {
            if (AlbumPhotos.Remove(photo))
            {
                removed++;
            }
        }

        SelectedAlbumPhoto = null;
        RefreshAlbumPhotoRows();
        Status = $"Removed {removed} photo(s) from the album.";
        UpdateAlbumPhotoSourceSelectionState();
    }

    public void ToggleAlbumPhotoSourceSelection(AlbumPhotoSourceViewModel photo)
    {
        photo.IsSelected = !photo.IsSelected;
        UpdateAlbumPhotoSourceSelectionState();
    }

    public void ToggleImportCandidateSelection(AlbumPhotoSourceViewModel photo)
    {
        photo.IsSelected = !photo.IsSelected;
    }

    [RelayCommand]
    private void ToggleSidebar()
    {
        IsSidebarOpen = !IsSidebarOpen;
    }

    [RelayCommand]
    private void CloseSidebar()
    {
        IsSidebarOpen = false;
    }

    [RelayCommand]
    private void ToggleCreateSidebar()
    {
        IsCreateSidebarExpanded = !IsCreateSidebarExpanded;
    }

    [RelayCommand]
    private void ToggleOpenSidebar()
    {
        IsOpenSidebarExpanded = !IsOpenSidebarExpanded;
    }

    [RelayCommand]
    private void ShowCurrentAlbum()
    {
        MainTabIndex = 1;
        IsSidebarOpen = false;
    }

    [RelayCommand]
    private void ShowSettings()
    {
        if (MainTabIndex != 2)
        {
            _settingsReturnTabIndex = MainTabIndex;
        }

        MainTabIndex = 2;
        IsSidebarOpen = false;
    }

    [RelayCommand]
    private void CloseSettings()
    {
        MainTabIndex = _settingsReturnTabIndex is 0 or 1
            ? _settingsReturnTabIndex
            : _currentManifest is null ? 0 : 1;
    }

    [RelayCommand]
    private void ShowCreateLocalToGoogleDrive()
    {
        SelectedAlbumType = AlbumTypes.FirstOrDefault(type => type.Id == LocalToGoogleDriveAlbumTypeId);
        MainTabIndex = 0;
        IsSidebarOpen = false;
    }

    [RelayCommand]
    private void ShowCreateLocalAlbum()
    {
        SelectedAlbumType = AlbumTypes.FirstOrDefault(type => type.Id == LocalAlbumTypeId);
        MainTabIndex = 0;
        IsSidebarOpen = false;
    }

    [RelayCommand]
    private void CancelAlbumCreation()
    {
        ResetCreateInputs();
        SelectedAlbumType = null;
        ShareLink = "";
        DriveFolderLink = "";
        IsDriveFolderPickerVisible = false;
        Status = "Create a Google Drive album or open a shared Picshare link.";
    }

    [RelayCommand]
    private async Task OpenAlbumAsync()
    {
        await OpenAlbumFromLinkAsync(OpenAlbumLink, saveHistory: true, showBusy: true);
    }

    [RelayCommand(CanExecute = nameof(CanOpenAlbumLink))]
    private async Task OpenAlbumFromSidebarAsync()
    {
        IsSidebarOpen = false;
        await OpenAlbumFromLinkAsync(OpenAlbumLink, saveHistory: true, showBusy: true);
    }

    [RelayCommand]
    private async Task OpenRecentAlbumAsync(RecentAlbumViewModel? recentAlbum)
    {
        if (recentAlbum is null)
        {
            return;
        }

        await OpenAlbumFromLinkAsync(recentAlbum.Link, saveHistory: true, showBusy: true);
    }

    private async Task OpenAlbumFromLinkAsync(string link, bool saveHistory, bool showBusy)
    {
        if (IsBusy)
        {
            return;
        }

        var localManifestPath = AlbumLinkParser.TryGetLocalManifestPath(link);
        var manifestFileId = localManifestPath is null
            ? AlbumLinkParser.TryGetManifestFileId(link)
            : null;
        if (string.IsNullOrWhiteSpace(manifestFileId) && string.IsNullOrWhiteSpace(localManifestPath))
        {
            Status = "Paste a Picshare link, Google Drive file link, manifest file id, or local album.json path.";
            return;
        }

        var previousManifest = _currentManifest;
        if (manifestFileId is not null && _googleTokenSet is null)
        {
            _pendingGoogleAuthorizationLink = link;
            GoogleAuthorizationMessage = "Sign in with Google to open this Google Drive album.";
            IsGoogleAuthorizationRequired = true;
            return;
        }
        CancellationTokenSource? cancellation = null;
        try
        {
            if (showBusy)
            {
                IsBusy = true;
            }

            _albumOpenCancellation?.Cancel();
            _albumOpenCancellation?.Dispose();
            cancellation = new CancellationTokenSource();
            _albumOpenCancellation = cancellation;
            IsAlbumOpenProgressVisible = true;
            AlbumOpenProgressValue = 0;
            AlbumOpenProgressMaximum = 4;
            AlbumOpenProgressMessage = "Opening album...";
            Status = AlbumOpenProgressMessage;
            await using var longRunningOperation = await BeginLongRunningOperationAsync(
                LongRunningOperationKind.AlbumOpen,
                "Opening Picshare album",
                AlbumOpenProgressMessage,
                AlbumOpenProgressValue,
                AlbumOpenProgressMaximum,
                cancellation.Token);

            var manifest = localManifestPath is not null
                ? await _albumLoader.LoadFromLocalFileAsync(localManifestPath, cancellation.Token)
                : await _albumLoader.LoadFromDriveFileAsync(manifestFileId!, cancellation.Token);
            AlbumOpenProgressValue = 1;
            AlbumOpenProgressMessage = "Checking album access...";
            DriveFolderLink = manifest.GoogleDrive?.AlbumFolderUrl ?? manifest.LocalFileSystem?.RootPath ?? "";
            ShareLink = GetAlbumShareLink(manifest);

            if (await RequiresGoogleAuthorizationPromptAsync(manifest, cancellation.Token))
            {
                PreparePendingAuthorizedAlbumOpen(manifest);
                return;
            }

            cancellation.Token.ThrowIfCancellationRequested();
            if (UsesLocalFileSystemBackend(manifest) && CreateLocalReviewerIdentity() is null)
            {
                StopFeedbackSync();
                StopFlowMonitor();
                _currentManifest = null;
                _feedbackSession = null;
                _feedbackDatabase = null;
                _feedbackStatus = null;
                _currentReviewerIdentity = null;
                CurrentAlbumTitle = manifest.Title;
                _albumImageListLoader.Clear();
                _visibleAlbumPhotoViewport.Clear();
                ReleaseAlbumPhotoImages();
                Photos.Clear();
                ClearCategoryRows();
                SelectViewedPhoto(null);
                ClosePhotoViewer();
                MainTabIndex = 2;
                Status = "Set an anonymous reviewer name in settings before opening this local album.";
                return;
            }

            AlbumOpenProgressValue = 2;
            AlbumOpenProgressMessage = "Loading local album state...";
            await LoadAlbumAsync(manifest, cancellation.Token, preferLocalFeedback: true, syncImmediately: true);
            if (_currentManifest is not null)
            {
                if (saveHistory)
                {
                    SaveOpenedAlbumReference(manifest, ShareLink);
                }
                else
                {
                    CurrentSidebarAlbum = CreateSidebarAlbum(manifest, ShareLink);
                }

                MainTabIndex = 1;
                OpenAlbumLink = "";
                AlbumOpenProgressValue = AlbumOpenProgressMaximum;
                AlbumOpenProgressMessage = "Album opened.";
                Status = $"Opened {manifest.Title} with {manifest.Photos.Count} photo(s).";
            }
        }
        catch (OperationCanceledException)
        {
            Status = "Album opening cancelled.";
            await RestoreAlbumAfterOpenCancellationAsync(previousManifest);
        }
        catch (Exception ex)
        {
            DiagnosticLogging.LogException(ex);
            if (manifestFileId is not null && !IsGoogleSignedIn)
            {
                _pendingGoogleAuthorizationLink = link;
                GoogleAuthorizationMessage = "Sign in with Google to open this Google Drive album.";
                IsGoogleAuthorizationRequired = true;
            }
            Status = ex.Message;
        }
        finally
        {
            if (cancellation is not null && ReferenceEquals(_albumOpenCancellation, cancellation))
            {
                IsAlbumOpenProgressVisible = false;
                ClearLongRunningOperation(LongRunningOperationKind.AlbumOpen);
                cancellation.Dispose();
                _albumOpenCancellation = null;
            }

            if (showBusy)
            {
                IsBusy = false;
            }
        }
    }

    [RelayCommand]
    private void CancelAlbumOpenProgress()
    {
        _albumOpenCancellation?.Cancel();
    }

    private async Task RestoreAlbumAfterOpenCancellationAsync(AlbumManifest? previousManifest)
    {
        if (previousManifest is null)
        {
            ClearOpenedAlbumState();
            return;
        }

        try
        {
            await LoadAlbumAsync(previousManifest, CancellationToken.None, preferLocalFeedback: true, syncImmediately: true);
            CurrentSidebarAlbum = CreateSidebarAlbum(previousManifest, GetAlbumShareLink(previousManifest));
            MainTabIndex = 1;
        }
        catch
        {
            ClearOpenedAlbumState();
        }
    }

    private async Task OpenLastAlbumOnStartupAsync(string link)
    {
        if (string.IsNullOrWhiteSpace(link))
        {
            return;
        }

        await OpenAlbumFromLinkAsync(link, saveHistory: false, showBusy: true);
    }

    private void PreparePendingAuthorizedAlbumOpen(AlbumManifest manifest)
    {
        StopFeedbackSync();
        StopFlowMonitor();
        _currentManifest = null;
        _feedbackSession = null;
        _feedbackDatabase = null;
        _feedbackStatus = null;
        _currentReviewerIdentity = null;
        IsFeedbackCommitted = false;
        IsFeedbackPassed = false;
        IsCommitConfirmationVisible = false;
        CommitConfirmationMessage = "";
        IsPassConfirmationVisible = false;
        PassConfirmationMessage = "";
        IsLeaveConfirmationVisible = false;
        LeaveConfirmationMessage = "";
        IsFeedbackLeft = false;
        IsCollectFeedbackConfirmationVisible = false;
        CollectFeedbackConfirmationMessage = "";
        CanCollectFeedback = false;
        IsCollectFeedbackVisible = false;
        CanStartNextRound = false;
        CanApplyRandomVerdict = false;
        CanFinalizeFeedback = false;
        _unfrozenCollectedPhotoCount = 0;
        _hasCollectedFeedback = false;
        _isFeedbackFinalized = false;
        IsAuthorFlowVisible = false;
        ClearFlowReviewers();
        _pendingGoogleAuthorizationManifest = manifest;
        CurrentAlbumTitle = manifest.Title;
        _albumImageListLoader.Clear();
        _visibleAlbumPhotoViewport.Clear();
        ReleaseAlbumPhotoImages();
        Photos.Clear();
        ClearCategoryRows();
        SelectViewedPhoto(null);
        UpdateFeedbackControlState();
        ClosePhotoViewer();
        GoogleAuthorizationMessage = "Sign in with Google to open this Google Drive album.";
        IsGoogleAuthorizationRequired = true;
        Status = "Google authorization is required before this album can be opened.";
    }

    private async Task LoadAlbumAsync(
        AlbumManifest manifest,
        CancellationToken cancellationToken,
        bool preferLocalFeedback,
        bool syncImmediately)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ClearAiPhotoOperationState();
        StopFeedbackSync();
        StopFlowMonitor();
        _currentManifest = manifest;
        _feedbackSession = null;
        _feedbackDatabase = null;
        _feedbackStatus = null;
        _currentReviewerIdentity = null;
        IsFeedbackCommitted = false;
        IsFeedbackPassed = false;
        IsCommitConfirmationVisible = false;
        CommitConfirmationMessage = "";
        IsPassConfirmationVisible = false;
        PassConfirmationMessage = "";
        IsLeaveConfirmationVisible = false;
        LeaveConfirmationMessage = "";
        IsFeedbackLeft = false;
        IsCollectFeedbackConfirmationVisible = false;
        CollectFeedbackConfirmationMessage = "";
        IsFinalizeConfirmationVisible = false;
        FinalizeConfirmationMessage = "";
        IsRandomVerdictConfirmationVisible = false;
        RandomVerdictConfirmationMessage = "";
        IsDeleteAlbumConfirmationVisible = false;
        DeleteAlbumConfirmationMessage = "";
        CanCollectFeedback = false;
        IsCollectFeedbackVisible = false;
        CanStartNextRound = false;
        CanApplyRandomVerdict = false;
        CanFinalizeFeedback = false;
        CanDeleteAlbum = false;
        _unfrozenCollectedPhotoCount = 0;
        _hasCollectedFeedback = false;
        _isFeedbackFinalized = false;
        IsAuthorFlowVisible = false;
        FlowStatus = "";
        ClearFlowReviewers();
        UpdateFeedbackControlState();

        CurrentAlbumTitle = manifest.Title;
        _albumImageListLoader.Clear();
        _visibleAlbumPhotoViewport.Clear();
        ReleaseAlbumPhotoImages();
        Photos.Clear();
        ClearCategoryRows();
        SelectViewedPhoto(null);
        ClosePhotoViewer();
        ClearBulkPhotoSelection();

        foreach (var photo in manifest.Photos)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Photos.Add(new AlbumPhotoViewModel(
                manifest.AlbumId,
                photo.Id,
                photo.FileName,
                photo.DownloadUrl,
                photo.ThumbnailDownloadUrl,
                photo.Width,
                photo.Height));
        }

        _albumImageListLoader.SetPhotos(Photos.ToList(), GetMaximumParallelism());
        UpdateAlbumPhotoCardSize(_lastAlbumPhotoListWidth);

        if (UsesReviewerFeedbackBackend(manifest))
        {
            await LoadReviewerFeedbackAsync(manifest, cancellationToken, preferLocalFeedback, syncImmediately);
        }

        ApplyFeedbackDatabaseToPhotos();
    }

    public async Task StartPhotoViewportLoadAsync(AlbumPhotoViewModel photo)
    {
        await Task.CompletedTask;
        photo.ResetImageLoadStatusesIfImageMissing();
        _albumImageListLoader.AddViewportPhoto(photo);
    }

    public void SetPhotoListLoadingPaused(bool paused)
    {
        _albumImageListLoader.SetListLoadingPaused(paused && !PreloadImagesWhileScrolling);
    }

    public AlbumImageBitmapLease? TryAcquireCachedPhotoThumbnail(AlbumPhotoViewModel photo) =>
        _imageCache.TryAcquireCachedThumbnail(photo.AlbumId, photo.PhotoId,
            Math.Max(1, (int)Math.Ceiling(photo.CardWidth)),
            Math.Max(1, (int)Math.Ceiling(photo.CardHeight - 40)));

    public void UpdateAlbumPhotoCardSize(double availableWidth)
    {
        if (availableWidth > 1)
        {
            _lastAlbumPhotoListWidth = availableWidth;
        }

        if (availableWidth <= 1 || Photos.Count == 0)
        {
            return;
        }

        var picturesPerRow = NormalizeNumberOfPicturesPerRow(NumberOfPicturesPerRow);
        const double itemSpacing = 12;
        const double captionHeight = 40;
        var cardWidth = Math.Max(1, Math.Floor((availableWidth - itemSpacing * Math.Max(0, picturesPerRow - 1)) / picturesPerRow));
        var size = _currentManifest?.Size;
        var imageAspect = size is { Width: > 0, Height: > 0 }
            ? (double)size.Height / size.Width
            : (double)DefaultAlbumImageHeight / DefaultAlbumImageWidth;
        var imageHeight = Math.Max(1, Math.Round(cardWidth * imageAspect));
        var cardHeight = imageHeight + captionHeight;
        var pixelWidth = Math.Max(1, (int)Math.Ceiling(cardWidth));
        var pixelHeight = Math.Max(1, (int)Math.Ceiling(imageHeight));
        var changed = Photos.Any(photo =>
            Math.Abs(photo.CardWidth - cardWidth) >= 0.5 ||
            Math.Abs(photo.CardHeight - cardHeight) >= 0.5);
        if (!changed)
        {
            return;
        }

        _albumImageListLoader.SetDetailedThumbnailSize(pixelWidth, pixelHeight);
        foreach (var photo in Photos)
        {
            photo.CardWidth = cardWidth;
            photo.CardHeight = cardHeight;
            photo.ReleaseCachedImage();
        }

        _albumImageListLoader.RestartPreservingState(GetMaximumParallelism());
    }

    public void StopPhotoViewportLoad(AlbumPhotoViewModel photo)
    {
        var registrationPhotos = _albumImageListLoader.RemoveLoadedViewportPhoto(photo);
        var currentPhotos = photo.DuplicateStackPhoto is not null && !ReferenceEquals(photo.DuplicateStackPhoto, photo)
            ? new[] { photo, photo.DuplicateStackPhoto }
            : new[] { photo };
        var removedPhotos = (registrationPhotos.Count > 0 ? registrationPhotos : currentPhotos)
            .Distinct()
            .ToList();
        var remainingViewportPhotos = _albumImageListLoader.GetListViewportPhotosSnapshot().ToHashSet();
        foreach (var removedPhoto in removedPhotos)
        {
            if (!remainingViewportPhotos.Contains(removedPhoto) && !IsPhotoViewerPriorityPhoto(removedPhoto))
            {
                removedPhoto.ReleaseCachedImage();
            }
        }
    }

    public void PrioritizePhotoViewportLoads(IReadOnlyList<AlbumPhotoViewModel> photos)
    {
        _albumImageListLoader.UpdateViewport(photos);
        var remainingViewportPhotos = _albumImageListLoader.GetListViewportPhotosSnapshot().ToHashSet();
        var removedPhotos = _visibleAlbumPhotoViewport.Except(remainingViewportPhotos).ToList();

        _visibleAlbumPhotoViewport.Clear();
        foreach (var photo in remainingViewportPhotos)
        {
            _visibleAlbumPhotoViewport.Add(photo);
        }

        foreach (var photo in removedPhotos)
        {
            if (IsPhotoViewerPriorityPhoto(photo))
            {
                continue;
            }

            photo.ReleaseCachedImage();
        }
    }

    public string DescribePhotoImageLoadState(AlbumPhotoViewModel photo)
    {
        return _albumImageListLoader.DescribePhotoImageLoadState(photo);
    }

    public void ClearPhotoViewportLoads()
    {
        var removedPhotos = _visibleAlbumPhotoViewport
            .Concat(_albumImageListLoader.GetListViewportPhotosSnapshot())
            .Distinct()
            .ToList();
        _albumImageListLoader.ClearViewport();
        _visibleAlbumPhotoViewport.Clear();
        foreach (var photo in removedPhotos)
        {
            if (IsPhotoViewerPriorityPhoto(photo))
            {
                continue;
            }

            photo.ReleaseCachedImage();
        }
    }

    private bool IsPhotoViewerPriorityPhoto(AlbumPhotoViewModel photo)
    {
        return IsPhotoViewerVisible &&
            (ReferenceEquals(_selectedViewedPhoto, photo) || PhotoViewerDuplicatePhotos.Contains(photo));
    }

    private void ReleasePhotoViewerPriorityImages()
    {
        var listViewportPhotos = _albumImageListLoader.GetListViewportPhotosSnapshot().ToHashSet();
        var photos = GetPhotoViewerPriorityPhotos()
            .Where(photo => !listViewportPhotos.Contains(photo))
            .ToList();
        foreach (var photo in photos)
        {
            photo.ReleaseCachedImage();
        }
    }

    private IReadOnlyList<AlbumPhotoViewModel> GetPhotoViewerPriorityPhotos()
    {
        return PhotoViewerDuplicatePhotos
            .Concat(_selectedViewedPhoto is null ? [] : new[] { _selectedViewedPhoto })
            .Distinct()
            .ToList();
    }

    public void TogglePhotoSelection(AlbumPhotoViewModel photo)
    {
        var before = CaptureSelectionIds();
        photo.IsSelectedForBulk = !photo.IsSelectedForBulk;
        UpdateBulkPhotoSelectionState();
        RecordSelectionChange(before, CaptureSelectionIds());
    }

    public async Task ShowDuplicatePhotoInViewerAsync(AlbumPhotoViewModel photo)
    {
        if (string.IsNullOrWhiteSpace(photo.DuplicateGroupId) || !_duplicateGroupsById.ContainsKey(photo.DuplicateGroupId))
        {
            return;
        }

        CancelPhotoViewerLoad();
        _albumImageListLoader.ClearPriorityPhotos();
        _isPhotoViewerDuplicateStripNavigationActive = true;
        _photoViewerCancellation = new CancellationTokenSource();
        var cancellation = _photoViewerCancellation;

        IsPhotoViewerVisible = true;
        SelectViewedPhoto(photo);
        AddRecentPhoto(photo);
        IsPhotoViewerActionsVisible = true;
        UpdatePhotoViewerDuplicateStripVisibility();
        PhotoViewerTitle = photo.FileName;
        PhotoViewerRotationDegrees = photo.RotationDegrees;
        PhotoViewerStatus = "Loading";
        SetPhotoViewerImageLease(null);

        try
        {
            var viewerImage = await LoadPhotoViewerOriginalWithFallbackAsync(photo, cancellation);
            if (ReferenceEquals(_photoViewerCancellation, cancellation))
            {
                SetPhotoViewerImageLease(viewerImage);
                PhotoViewerStatus = "Original loaded";
                _ = LoadViewedPhotoDisplayImageAsync(photo, cancellation);
                _ = PreloadPhotoViewerDuplicatePhotosAsync(cancellation);
            }
            else
            {
                viewerImage.Dispose();
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            DiagnosticLogging.LogException(ex);
            if (ReferenceEquals(_photoViewerCancellation, cancellation))
            {
                PhotoViewerStatus = ex.Message;
            }
        }
    }

    public bool CanNavigatePhotoViewerDuplicateStrip => _isPhotoViewerDuplicateStripNavigationActive &&
        PhotoViewerDuplicatePhotos.Count > 1 &&
        _selectedViewedPhoto is not null &&
        PhotoViewerDuplicatePhotos.Contains(_selectedViewedPhoto);

    public async Task<bool> MovePhotoViewerInDuplicateStripAsync(int offset)
    {
        if (!CanNavigatePhotoViewerDuplicateStrip || _selectedViewedPhoto is null)
        {
            return false;
        }

        var currentIndex = PhotoViewerDuplicatePhotos.IndexOf(_selectedViewedPhoto);
        if (currentIndex < 0)
        {
            return false;
        }

        var nextIndex = (currentIndex + offset) % PhotoViewerDuplicatePhotos.Count;
        if (nextIndex < 0)
        {
            nextIndex += PhotoViewerDuplicatePhotos.Count;
        }

        await ShowDuplicatePhotoInViewerAsync(PhotoViewerDuplicatePhotos[nextIndex]);
        return true;
    }

    private async Task PreloadPhotoViewerDuplicatePhotosAsync(CancellationTokenSource cancellation)
    {
        var photos = PhotoViewerDuplicatePhotos.ToList();
        if (_selectedViewedPhoto is not null)
        {
            photos = photos
                .OrderBy(photo => ReferenceEquals(photo, _selectedViewedPhoto) ? 0 : 1)
                .ToList();
        }

        foreach (var photo in photos)
        {
            if (!IsCurrentPhotoViewerLoad(cancellation))
            {
                return;
            }

            if (ReferenceEquals(_selectedViewedPhoto, photo) || PhotoViewerDuplicatePhotos.Contains(photo))
            {
                _albumImageListLoader.AddPriorityPhoto(photo);
            }

            await Task.Yield();
        }
    }

    private async Task LoadViewedPhotoDisplayImageAsync(AlbumPhotoViewModel photo, CancellationTokenSource cancellation)
    {
        try
        {
            if (!IsCurrentPhotoViewerLoad(cancellation) || !ReferenceEquals(_selectedViewedPhoto, photo))
            {
                return;
            }

            _albumImageListLoader.AddPriorityPhoto(photo);
            await Task.CompletedTask;
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            // The full viewer already reports original-image loading errors.
        }
    }

    private bool IsCurrentPhotoViewerLoad(CancellationTokenSource cancellation)
    {
        try
        {
            return ReferenceEquals(_photoViewerCancellation, cancellation) &&
                !cancellation.IsCancellationRequested &&
                IsPhotoViewerVisible;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
    }

    public async Task DownloadSelectedPhotosAsync(string destinationPath, bool asArchive)
    {
        if (string.IsNullOrWhiteSpace(destinationPath))
        {
            Status = asArchive ? "Choose a destination archive file." : "Choose a destination folder.";
            return;
        }

        var photos = GetSelectedPhotos().ToList();
        if (photos.Count == 0)
        {
            Status = "Select at least one photo.";
            return;
        }

        _albumDownloadCancellation?.Cancel();
        _albumDownloadCancellation?.Dispose();
        _albumDownloadCancellation = new CancellationTokenSource();
        var cancellation = _albumDownloadCancellation;

        IsAlbumDownloadProgressVisible = true;
        AlbumDownloadProgressValue = 0;
        AlbumDownloadProgressMaximum = Math.Max(1, photos.Count);
        AlbumDownloadProgressMessage = asArchive
            ? "Preparing selected photo archive..."
            : "Preparing selected photo download...";
        AlbumDownloadProgressWarning = "";
        await using var longRunningOperation = await BeginLongRunningOperationAsync(
            LongRunningOperationKind.Download,
            "Picshare download",
            AlbumDownloadProgressMessage,
            AlbumDownloadProgressValue,
            AlbumDownloadProgressMaximum,
            cancellation.Token);

        try
        {
            if (asArchive)
            {
                await DownloadPhotoArchiveAsync(
                    photos,
                    destinationPath,
                    "selected photos",
                    cancellation.Token);
            }
            else
            {
                await DownloadPhotoFilesAsync(
                    photos,
                    destinationPath,
                    "selected photos",
                    cancellation.Token);
            }

            if (ReferenceEquals(_albumDownloadCancellation, cancellation))
            {
                AlbumDownloadProgressMessage = asArchive
                    ? "Selected photo archive complete."
                    : "Selected photo download complete.";
                AlbumDownloadProgressWarning = "";
                Status = AlbumDownloadProgressMessage;
            }
        }
        catch (OperationCanceledException)
        {
            if (ReferenceEquals(_albumDownloadCancellation, cancellation))
            {
                AlbumDownloadProgressMessage = "Selected photo download cancelled.";
                AlbumDownloadProgressWarning = "";
                Status = "Selected photo download cancelled.";
            }
        }
        catch (Exception ex)
        {
            DiagnosticLogging.LogException(ex);
            if (ReferenceEquals(_albumDownloadCancellation, cancellation))
            {
                AlbumDownloadProgressMessage = ex.Message;
                AlbumDownloadProgressWarning = "";
                Status = ex.Message;
            }
        }
        finally
        {
            if (ReferenceEquals(_albumDownloadCancellation, cancellation))
            {
                IsAlbumDownloadProgressVisible = false;
                ClearLongRunningOperation(LongRunningOperationKind.Download);
                _albumDownloadCancellation.Dispose();
                _albumDownloadCancellation = null;
            }
        }
    }

    private async Task UndoFeedbackActionCoreAsync()
    {
        if (!CanUndoFeedbackAction || _feedbackSession is null || _feedbackDatabase is null)
        {
            return;
        }

        var entry = _feedbackUndoHistory[^1];
        _feedbackUndoHistory.RemoveAt(_feedbackUndoHistory.Count - 1);
        _feedbackRedoHistory.Add(entry);
        NotifyFeedbackUndoStateChanged();

        var shouldRestoreView = IsCurrentViewState(entry.AfterView);
        RestoreFeedbackUndoRegion(_feedbackDatabase, entry.RegionBefore);
        await _reviewerFeedbackService.RestoreLocalDatabaseAsync(
            _feedbackSession,
            _feedbackDatabase,
            CancellationToken.None);

        ApplyFeedbackDatabaseToPhotos();
        UpdateFeedbackControlState();
        UpdateCurrentPhotoActionVisibility();
        UpdateBulkPhotoSelectionState();
        _ = SyncFeedbackAsync();

        if (shouldRestoreView)
        {
            await RestoreViewStateAsync(entry.BeforeView);
        }

        Status = $"Undid: {entry.Description}.";
    }

    private async Task RedoFeedbackActionCoreAsync()
    {
        if (!CanRedoFeedbackAction || _feedbackSession is null || _feedbackDatabase is null)
        {
            return;
        }

        var entry = _feedbackRedoHistory[^1];
        _feedbackRedoHistory.RemoveAt(_feedbackRedoHistory.Count - 1);
        _feedbackUndoHistory.Add(entry);
        NotifyFeedbackUndoStateChanged();

        var shouldRestoreView = IsCurrentViewState(entry.BeforeView);
        RestoreFeedbackUndoRegion(_feedbackDatabase, entry.RegionAfter);
        await _reviewerFeedbackService.RestoreLocalDatabaseAsync(
            _feedbackSession,
            _feedbackDatabase,
            CancellationToken.None);

        ApplyFeedbackDatabaseToPhotos();
        UpdateFeedbackControlState();
        UpdateCurrentPhotoActionVisibility();
        UpdateBulkPhotoSelectionState();
        _ = SyncFeedbackAsync();

        if (shouldRestoreView)
        {
            await RestoreViewStateAsync(entry.AfterView);
        }

        Status = $"Redid: {entry.Description}.";
    }

    private FeedbackUndoScope? BeginFeedbackUndo(string description, IEnumerable<string> affectedPhotoIds)
    {
        if (_feedbackDatabase is null)
        {
            return null;
        }

        return new FeedbackUndoScope(
            description,
            CaptureFeedbackUndoRegion(affectedPhotoIds),
            CaptureViewState());
    }

    private void CompleteFeedbackUndo(FeedbackUndoScope? scope)
    {
        if (scope is null)
        {
            return;
        }

        if (_feedbackUndoHistory.LastOrDefault() is { } lastEntry &&
            IsSameFeedbackUndoAction(lastEntry, scope))
        {
            return;
        }

        _feedbackUndoHistory.Add(new FeedbackUndoEntry(
            scope.Description,
            scope.RegionBefore,
            CaptureFeedbackUndoRegion(scope.RegionBefore.AffectedPhotoIds),
            scope.BeforeView,
            CaptureViewState()));
        if (_feedbackUndoHistory.Count > FeedbackUndoCapacity)
        {
            _feedbackUndoHistory.RemoveAt(0);
        }

        _feedbackRedoHistory.Clear();
        NotifyFeedbackUndoStateChanged();
    }

    private static bool IsSameFeedbackUndoAction(FeedbackUndoEntry entry, FeedbackUndoScope scope)
    {
        return string.Equals(entry.Description, scope.Description, StringComparison.Ordinal) &&
            AreFeedbackUndoRegionsEqual(entry.RegionBefore, scope.RegionBefore);
    }

    private static bool AreFeedbackUndoRegionsEqual(FeedbackUndoRegion left, FeedbackUndoRegion right)
    {
        return left.AffectedPhotoIds.Order(StringComparer.Ordinal).SequenceEqual(
                right.AffectedPhotoIds.Order(StringComparer.Ordinal),
                StringComparer.Ordinal) &&
            AreFeedbackUndoCategoriesEqual(left.Categories, right.Categories) &&
            left.Rotations.OrderBy(rotation => rotation.PhotoId, StringComparer.Ordinal)
                .SequenceEqual(right.Rotations.OrderBy(rotation => rotation.PhotoId, StringComparer.Ordinal)) &&
            AreDuplicateGroupsEqual(left.DuplicateGroups, right.DuplicateGroups);
    }

    private static bool AreFeedbackUndoCategoriesEqual(
        IReadOnlyList<FeedbackUndoCategoryValue> left,
        IReadOnlyList<FeedbackUndoCategoryValue> right)
    {
        var leftByPhoto = left.OrderBy(category => category.PhotoId, StringComparer.Ordinal).ToList();
        var rightByPhoto = right.OrderBy(category => category.PhotoId, StringComparer.Ordinal).ToList();
        if (leftByPhoto.Count != rightByPhoto.Count)
        {
            return false;
        }

        return leftByPhoto.Zip(rightByPhoto).All(pair =>
            string.Equals(pair.First.PhotoId, pair.Second.PhotoId, StringComparison.Ordinal) &&
            pair.First.HadValue == pair.Second.HadValue &&
            string.Equals(pair.First.Value, pair.Second.Value, StringComparison.Ordinal));
    }

    private static bool AreDuplicateGroupsEqual(
        IReadOnlyList<DuplicatePhotoGroup> left,
        IReadOnlyList<DuplicatePhotoGroup> right)
    {
        var leftById = left.OrderBy(group => group.Id, StringComparer.Ordinal).ToList();
        var rightById = right.OrderBy(group => group.Id, StringComparer.Ordinal).ToList();
        if (leftById.Count != rightById.Count)
        {
            return false;
        }

        return leftById.Zip(rightById).All(pair =>
            string.Equals(pair.First.Id, pair.Second.Id, StringComparison.Ordinal) &&
            string.Equals(pair.First.BestPhotoId, pair.Second.BestPhotoId, StringComparison.Ordinal) &&
            pair.First.PhotoIds.Order(StringComparer.Ordinal).SequenceEqual(
                pair.Second.PhotoIds.Order(StringComparer.Ordinal),
                StringComparer.Ordinal));
    }

    private void ClearFeedbackUndoHistory()
    {
        if (_feedbackUndoHistory.Count == 0)
        {
            return;
        }

        _feedbackUndoHistory.Clear();
        _feedbackRedoHistory.Clear();
        NotifyFeedbackUndoStateChanged();
    }

    private void NotifyFeedbackUndoStateChanged()
    {
        OnPropertyChanged(nameof(CanUndoFeedbackAction));
        OnPropertyChanged(nameof(CanRedoFeedbackAction));
        OnPropertyChanged(nameof(UndoFeedbackActionDescription));
        OnPropertyChanged(nameof(RedoFeedbackActionDescription));
        UndoFeedbackActionCommand.NotifyCanExecuteChanged();
        RedoFeedbackActionCommand.NotifyCanExecuteChanged();
    }

    private FeedbackUndoViewState CaptureViewState()
    {
        return new FeedbackUndoViewState(
            IsPhotoViewerVisible,
            _selectedViewedPhoto?.PhotoId ?? "",
            _activeReviewTabId,
            GetSelectedPhotos().Select(photo => photo.PhotoId).Order(StringComparer.Ordinal).ToList());
    }

    private bool IsCurrentViewState(FeedbackUndoViewState state)
    {
        var current = CaptureViewState();
        return current.IsPhotoViewerVisible == state.IsPhotoViewerVisible &&
            string.Equals(current.ViewedPhotoId, state.ViewedPhotoId, StringComparison.Ordinal) &&
            string.Equals(current.ActiveReviewTabId, state.ActiveReviewTabId, StringComparison.Ordinal) &&
            current.SelectedPhotoIds.SequenceEqual(state.SelectedPhotoIds, StringComparer.Ordinal);
    }

    private async Task RestoreViewStateAsync(FeedbackUndoViewState state)
    {
        SetActiveReviewTab(state.ActiveReviewTabId);
        foreach (var photo in Photos)
        {
            photo.IsSelectedForBulk = state.SelectedPhotoIds.Contains(photo.PhotoId, StringComparer.Ordinal);
        }

        UpdateBulkPhotoSelectionState();

        if (!state.IsPhotoViewerVisible)
        {
            ClosePhotoViewer();
            return;
        }

        var photoToView = Photos.FirstOrDefault(photo =>
            string.Equals(photo.PhotoId, state.ViewedPhotoId, StringComparison.Ordinal));
        if (photoToView is not null)
        {
            await OpenPhotoViewerAsync(photoToView);
        }
    }

    private FeedbackUndoRegion CaptureFeedbackUndoRegion(IEnumerable<string> affectedPhotoIds)
    {
        if (_feedbackDatabase is null)
        {
            throw new InvalidOperationException("No feedback database is available.");
        }

        var affectedIds = affectedPhotoIds
            .Where(photoId => !string.IsNullOrWhiteSpace(photoId))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var affectedIdSet = affectedIds.ToHashSet(StringComparer.Ordinal);
        var categories = affectedIds
            .Select(photoId => new FeedbackUndoCategoryValue(
                photoId,
                _feedbackDatabase.PhotoCategories.TryGetValue(photoId, out var category),
                _feedbackDatabase.PhotoCategories.TryGetValue(photoId, out var storedCategory) ? storedCategory : ""))
            .ToList();
        var duplicateGroups = _feedbackDatabase.DuplicateGroups
            .Where(group => group.PhotoIds.Any(affectedIdSet.Contains))
            .Select(CloneDuplicateGroup)
            .ToList();

        var rotations = affectedIds.Select(id => new FeedbackUndoRotationValue(id,
            _feedbackDatabase.PhotoRotations.ContainsKey(id), _feedbackDatabase.PhotoRotations.GetValueOrDefault(id))).ToList();
        return new FeedbackUndoRegion(affectedIds, categories, duplicateGroups, rotations);
    }

    private static void RestoreFeedbackUndoRegion(
        ReviewerFeedbackDatabase database,
        FeedbackUndoRegion region)
    {
        foreach (var category in region.Categories)
        {
            if (category.HadValue)
            {
                database.PhotoCategories[category.PhotoId] = category.Value;
            }
            else
            {
                database.PhotoCategories.Remove(category.PhotoId);
            }
        }

        var affectedIdSet = region.AffectedPhotoIds.ToHashSet(StringComparer.Ordinal);
        foreach (var rotation in region.Rotations)
        {
            if (rotation.HadValue) database.PhotoRotations[rotation.PhotoId] = rotation.Value;
            // Undoing an applied rotation is also an explicit preference. Returning to the
            // former default must retain a known 0 so AI cannot overwrite that choice.
            else if (database.PhotoRotations.ContainsKey(rotation.PhotoId)) database.PhotoRotations[rotation.PhotoId] = 0;
        }
        database.DuplicateGroups.RemoveAll(group => group.PhotoIds.Any(affectedIdSet.Contains));
        database.DuplicateGroups.AddRange(region.DuplicateGroups.Select(CloneDuplicateGroup));
    }

    private static DuplicatePhotoGroup CloneDuplicateGroup(DuplicatePhotoGroup group)
    {
        return new DuplicatePhotoGroup
        {
            Id = group.Id,
            PhotoIds = group.PhotoIds.ToList(),
            BestPhotoId = group.BestPhotoId
        };
    }

    private async Task SetCurrentPhotoCategoryAsync(string category)
    {
        if (_selectedViewedPhoto is null || _selectedViewedPhoto.IsFrozen || IsFeedbackCommitted || IsFeedbackPassed)
        {
            return;
        }

        var changedPhoto = _selectedViewedPhoto;
        var sourceCategory = _selectedViewedPhotoSourceCategory;
        var sourceReviewTabId = _selectedViewedPhotoSourceReviewTabId;
        var sourcePhotosBeforeChange = GetPhotosForCategory(sourceCategory).ToList();
        var changedPhotoIndex = sourcePhotosBeforeChange.FindIndex(photo => ReferenceEquals(photo, changedPhoto));
        var photosToUpdate = GetDuplicateGroupMembers(changedPhoto).ToList();
        var undo = BeginFeedbackUndo(
            $"Set {changedPhoto.FileName} to {GetCategoryDisplayName(category)}",
            photosToUpdate.Select(photo => photo.PhotoId));
        foreach (var photo in photosToUpdate)
        {
            photo.Category = category;
        }

        if (_feedbackSession is not null && _feedbackDatabase is not null)
        {
            foreach (var photo in photosToUpdate)
            {
                if (string.IsNullOrWhiteSpace(category))
                {
                    await _reviewerFeedbackService.RemoveLocalDecisionAsync(
                        _feedbackSession,
                        _feedbackDatabase,
                        photo.PhotoId,
                        CancellationToken.None);
                }
                else
                {
                    await _reviewerFeedbackService.SaveLocalDecisionAsync(
                        _feedbackSession,
                        _feedbackDatabase,
                        photo.PhotoId,
                        category,
                        CancellationToken.None);
                }
            }
            _ = SyncFeedbackAsync();
        }

        RebuildCategoryRows();
        UpdateCurrentPhotoActionVisibility();
        Status = string.IsNullOrWhiteSpace(category)
            ? $"{changedPhoto.FileName} moved to Todo."
            : $"{changedPhoto.FileName} marked as {GetCategoryDisplayName(category)}.";

        if (string.Equals(sourceReviewTabId, UnresolvedDuplicatesReviewTabId, StringComparison.Ordinal))
        {
            SelectViewedPhoto(changedPhoto);
        }
        else
        {
            await AdvanceFullImageViewerAfterCategoryChangeAsync(sourceCategory, changedPhotoIndex);
        }

        CompleteFeedbackUndo(undo);
    }

    private async Task RotateCurrentPhotoAsync(int degrees)
    {
        if (_selectedViewedPhoto is null)
        {
            return;
        }

        var photo = _selectedViewedPhoto;
        var undo = BeginFeedbackUndo("Rotate photo", [photo.PhotoId]);
        var rotation = NormalizeRotationDegrees(photo.RotationDegrees + degrees);
        photo.RotationDegrees = rotation;
        photo.HasKnownOrientation = true;
        PhotoViewerRotationDegrees = rotation;

        if (_feedbackSession is not null && _feedbackDatabase is not null)
        {
            await _reviewerFeedbackService.SaveLocalPhotoRotationAsync(
                _feedbackSession,
                _feedbackDatabase,
                photo.PhotoId,
                rotation,
                CancellationToken.None);
            _ = SyncFeedbackAsync();
        }

        Status = rotation == 0
            ? $"{photo.FileName} rotation reset."
            : $"{photo.FileName} rotated {rotation} degrees.";
        CompleteFeedbackUndo(undo);
        NotifyAiDuplicateAvailability();
    }

    private async Task SetSelectedPhotosCategoryAsync(string category)
    {
        var photos = GetSelectedPhotos().ToList();
        if (photos.Count == 0 || !CanApplyBulkCategory(category, photos))
        {
            return;
        }

        var photosToUpdate = photos
            .SelectMany(GetDuplicateGroupMembers)
            .Distinct()
            .ToList();
        var undo = BeginFeedbackUndo(
            $"Set {photos.Count} selected photo(s) to {GetCategoryDisplayName(category)}",
            photosToUpdate.Select(photo => photo.PhotoId));

        foreach (var photo in photosToUpdate)
        {
            photo.Category = category;
            if (_feedbackSession is null || _feedbackDatabase is null)
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(category))
            {
                await _reviewerFeedbackService.RemoveLocalDecisionAsync(
                    _feedbackSession,
                    _feedbackDatabase,
                    photo.PhotoId,
                    CancellationToken.None);
            }
            else
            {
                await _reviewerFeedbackService.SaveLocalDecisionAsync(
                    _feedbackSession,
                    _feedbackDatabase,
                    photo.PhotoId,
                    category,
                    CancellationToken.None);
            }
        }

        if (_feedbackSession is not null && _feedbackDatabase is not null)
        {
            _ = SyncFeedbackAsync();
        }

        ClearBulkPhotoSelection();
        RebuildCategoryRows();
        UpdateCurrentPhotoActionVisibility();
        Status = string.IsNullOrWhiteSpace(category)
            ? $"{photos.Count} photo(s) moved to Todo."
            : $"{photos.Count} photo(s) marked as {GetCategoryDisplayName(category)}.";
        CompleteFeedbackUndo(undo);
    }

    private async Task RotateSelectedPhotosAsync(int degrees)
    {
        var photos = GetSelectedPhotos().ToList();
        if (photos.Count == 0)
        {
            return;
        }

        var undo = BeginFeedbackUndo("Rotate selected photos", photos.Select(photo => photo.PhotoId));
        foreach (var photo in photos)
        {
            var rotation = NormalizeRotationDegrees(photo.RotationDegrees + degrees);
            photo.RotationDegrees = rotation;
            photo.HasKnownOrientation = true;

            if (_feedbackSession is null || _feedbackDatabase is null)
            {
                continue;
            }

            await _reviewerFeedbackService.SaveLocalPhotoRotationAsync(
                _feedbackSession,
                _feedbackDatabase,
                photo.PhotoId,
                rotation,
                CancellationToken.None);
        }

        if (_selectedViewedPhoto is not null && photos.Contains(_selectedViewedPhoto))
        {
            PhotoViewerRotationDegrees = _selectedViewedPhoto.RotationDegrees;
        }

        if (_feedbackSession is not null && _feedbackDatabase is not null)
        {
            _ = SyncFeedbackAsync();
        }

        Status = degrees < 0
            ? $"Rotated {photos.Count} selected photo(s) left."
            : $"Rotated {photos.Count} selected photo(s) right.";
        CompleteFeedbackUndo(undo);
        NotifyAiDuplicateAvailability();
    }

    private async Task MarkSelectedPhotosAsDuplicatesCoreAsync()
    {
        var photos = GetSelectedPhotos()
            .SelectMany(GetDuplicateGroupMembers)
            .Distinct()
            .ToList();
        if (photos.Count < 2 || photos.Any(photo => photo.IsFrozen) || _feedbackSession is null || _feedbackDatabase is null)
        {
            return;
        }

        var undo = BeginFeedbackUndo(
            $"Mark {photos.Count} photo(s) as duplicates",
            photos.Select(photo => photo.PhotoId));
        var category = GetHighestPriorityCategory(photos.Select(photo => photo.Category));
        foreach (var photo in photos)
        {
            photo.Category = category;
            if (string.IsNullOrWhiteSpace(category))
            {
                await _reviewerFeedbackService.RemoveLocalDecisionAsync(
                    _feedbackSession,
                    _feedbackDatabase,
                    photo.PhotoId,
                    CancellationToken.None);
            }
            else
            {
                await _reviewerFeedbackService.SaveLocalDecisionAsync(
                    _feedbackSession,
                    _feedbackDatabase,
                    photo.PhotoId,
                    category,
                    CancellationToken.None);
            }
        }

        await _reviewerFeedbackService.SaveLocalDuplicateGroupAsync(
            _feedbackSession,
            _feedbackDatabase,
            photos.Select(photo => photo.PhotoId).ToList(),
            CancellationToken.None);

        _ = SyncFeedbackAsync();
        ClearBulkPhotoSelection();
        ApplyDuplicateGroupsToPhotos();
        RebuildCategoryRows();
        UpdateCurrentPhotoActionVisibility();
        Status = $"Marked {photos.Count} photo(s) as duplicates.";
        CompleteFeedbackUndo(undo);
    }

    private async Task MarkCurrentPhotoSameAsPreviousCoreAsync()
    {
        if (_selectedViewedPhoto is null || !CanMarkCurrentPhotoSameAsPrevious || _feedbackSession is null || _feedbackDatabase is null)
        {
            return;
        }

        var previousRecentPhoto = RecentPhotos.Count > 1 ? ResolveRecentPhoto(RecentPhotos[1]) : null;
        if (previousRecentPhoto is null || ReferenceEquals(previousRecentPhoto, _selectedViewedPhoto))
        {
            return;
        }

        var changedPhoto = _selectedViewedPhoto;
        var sourceCategory = _selectedViewedPhotoSourceCategory;
        var sourceReviewTabId = _selectedViewedPhotoSourceReviewTabId;
        var sourcePhotosBeforeChange = GetPhotosForCategory(sourceCategory).ToList();
        var changedPhotoIndex = sourcePhotosBeforeChange.FindIndex(photo => ReferenceEquals(photo, GetPhotoViewerNavigationAnchor(changedPhoto)));
        var photos = GetDuplicateGroupMembers(previousRecentPhoto)
            .Concat(GetDuplicateGroupMembers(changedPhoto))
            .Distinct()
            .ToList();
        if (photos.Count < 2 || photos.Any(photo => photo.IsFrozen))
        {
            return;
        }

        var category = previousRecentPhoto.Category;
        var undo = BeginFeedbackUndo(
            $"Mark {changedPhoto.FileName} same as {previousRecentPhoto.FileName}",
            photos.Select(photo => photo.PhotoId));
        foreach (var photo in photos)
        {
            photo.Category = category;
            if (string.IsNullOrWhiteSpace(category))
            {
                await _reviewerFeedbackService.RemoveLocalDecisionAsync(
                    _feedbackSession,
                    _feedbackDatabase,
                    photo.PhotoId,
                    CancellationToken.None);
            }
            else
            {
                await _reviewerFeedbackService.SaveLocalDecisionAsync(
                    _feedbackSession,
                    _feedbackDatabase,
                    photo.PhotoId,
                    category,
                    CancellationToken.None);
            }
        }

        await _reviewerFeedbackService.SaveLocalDuplicateGroupAsync(
            _feedbackSession,
            _feedbackDatabase,
            photos.Select(photo => photo.PhotoId).ToList(),
            CancellationToken.None);

        _ = SyncFeedbackAsync();
        ApplyDuplicateGroupsToPhotos();
        RebuildCategoryRows();
        UpdateCurrentPhotoActionVisibility();
        Status = $"{changedPhoto.FileName} marked same as {previousRecentPhoto.FileName}.";
        if (string.Equals(sourceReviewTabId, UnresolvedDuplicatesReviewTabId, StringComparison.Ordinal))
        {
            await AdvanceFullImageViewerAfterReviewTabItemResolvedAsync(sourceReviewTabId, changedPhotoIndex);
        }
        else
        {
            await AdvanceFullImageViewerAfterCategoryChangeAsync(sourceCategory, changedPhotoIndex);
        }

        CompleteFeedbackUndo(undo);
    }

    private async Task RemoveCurrentPhotoFromDuplicatesCoreAsync()
    {
        if (_selectedViewedPhoto is null || _feedbackSession is null || _feedbackDatabase is null || string.IsNullOrWhiteSpace(_selectedViewedPhoto.DuplicateGroupId))
        {
            return;
        }

        var photo = _selectedViewedPhoto;
        var sourceGroupId = photo.DuplicateGroupId;
        var sourceReviewTabId = _selectedViewedPhotoSourceReviewTabId;
        var sourceMembers = _duplicateGroupsById.TryGetValue(sourceGroupId, out var members)
            ? members.ToList()
            : [photo];
        var undo = BeginFeedbackUndo(
            $"Remove {photo.FileName} from duplicates",
            sourceMembers.Select(member => member.PhotoId));
        var sourceMemberIndex = sourceMembers.FindIndex(member => ReferenceEquals(member, photo));
        var sourceTabPhotos = GetPhotosForReviewTab(sourceReviewTabId).ToList();
        var sourceTabIndex = sourceTabPhotos.FindIndex(candidate =>
            ReferenceEquals(candidate, GetPhotoViewerNavigationAnchor(photo)));

        await _reviewerFeedbackService.RemoveLocalPhotoFromDuplicateGroupAsync(
            _feedbackSession,
            _feedbackDatabase,
            photo.PhotoId,
            CancellationToken.None);

        _ = SyncFeedbackAsync();
        ApplyDuplicateGroupsToPhotos();
        RebuildCategoryRows();
        Status = $"{photo.FileName} removed from duplicates.";
        if (string.Equals(sourceReviewTabId, UnresolvedDuplicatesReviewTabId, StringComparison.Ordinal))
        {
            await OpenNextPhotoAfterDuplicateRemovalAsync(
                sourceGroupId,
                sourceMembers,
                sourceMemberIndex,
                sourceReviewTabId,
                sourceTabIndex);
        }
        else
        {
            SelectViewedPhoto(photo);
        }

        CompleteFeedbackUndo(undo);
    }

    private async Task ToggleCurrentPhotoBestInDuplicateGroupCoreAsync()
    {
        if (_selectedViewedPhoto is null || _feedbackSession is null || _feedbackDatabase is null || string.IsNullOrWhiteSpace(_selectedViewedPhoto.DuplicateGroupId))
        {
            return;
        }

        var photo = _selectedViewedPhoto;
        var groupId = photo.DuplicateGroupId;
        var isBest = !photo.IsBestInDuplicateGroup;
        var affectedBestGroupPhotoIds = _duplicateGroupsById.TryGetValue(groupId, out var affectedBestGroupMembers)
            ? affectedBestGroupMembers.Select(member => member.PhotoId).ToList()
            : [photo.PhotoId];
        var undo = isBest
            ? BeginFeedbackUndo($"Mark {photo.FileName} as best", affectedBestGroupPhotoIds)
            : null;
        var shouldAdvanceAfterBestSelection = isBest &&
            string.Equals(_selectedViewedPhotoSourceReviewTabId, UnresolvedDuplicatesReviewTabId, StringComparison.Ordinal);
        var sourcePhotosBeforeChange = shouldAdvanceAfterBestSelection
            ? GetPhotosForReviewTab(_selectedViewedPhotoSourceReviewTabId).ToList()
            : [];
        var changedPhotoIndex = sourcePhotosBeforeChange.FindIndex(candidate =>
            ReferenceEquals(candidate, GetPhotoViewerNavigationAnchor(photo)));
        await _reviewerFeedbackService.SetLocalDuplicateGroupBestPhotoAsync(
            _feedbackSession,
            _feedbackDatabase,
            groupId,
            photo.PhotoId,
            isBest,
            CancellationToken.None);

        _ = SyncFeedbackAsync();
        ApplyDuplicateGroupsToPhotos();
        RebuildCategoryRows();
        SelectViewedPhoto(photo);
        Status = isBest
            ? $"{photo.FileName} marked as best in the group."
            : $"{photo.FileName} unmarked as best in the group.";

        if (shouldAdvanceAfterBestSelection)
        {
            await AdvanceFullImageViewerAfterReviewTabItemResolvedAsync(_selectedViewedPhotoSourceReviewTabId, changedPhotoIndex);
        }

        CompleteFeedbackUndo(undo);
    }

    partial void OnPhotoViewerImageChanging(Bitmap? value)
    {
        if (PhotoViewerImage is null || ReferenceEquals(PhotoViewerImage, value) || _isApplyingPhotoViewerImageLease)
        {
            return;
        }

        if (_photoViewerImageLease is not null)
        {
            _photoViewerImageLease.Dispose();
            _photoViewerImageLease = null;
            return;
        }

        if (PhotoViewerImage is not null)
        {
            PhotoViewerImage.Dispose();
        }
    }

    private void SetPhotoViewerImageLease(AlbumImageBitmapLease? value)
    {
        var oldLease = _photoViewerImageLease;
        _photoViewerImageLease = value;
        _isApplyingPhotoViewerImageLease = true;
        try
        {
            PhotoViewerImage = value?.Bitmap;
        }
        finally
        {
            _isApplyingPhotoViewerImageLease = false;
        }

        if (!ReferenceEquals(oldLease, value))
        {
            oldLease?.Dispose();
        }
    }

    partial void OnPreviousRecentPhotoIconImageChanging(Bitmap? value)
    {
        if (PreviousRecentPhotoIconImage is null ||
            ReferenceEquals(PreviousRecentPhotoIconImage, value) ||
            _isApplyingPreviousRecentPhotoIconImageLease)
        {
            return;
        }

        if (_previousRecentPhotoIconImageLease is not null)
        {
            _previousRecentPhotoIconImageLease.Dispose();
            _previousRecentPhotoIconImageLease = null;
            return;
        }

        PreviousRecentPhotoIconImage.Dispose();
    }

    private void SetPreviousRecentPhotoIconImageLease(AlbumImageBitmapLease? value)
    {
        var oldLease = _previousRecentPhotoIconImageLease;
        _previousRecentPhotoIconImageLease = value;
        _isApplyingPreviousRecentPhotoIconImageLease = true;
        try
        {
            PreviousRecentPhotoIconImage = value?.Bitmap;
            OnPropertyChanged(nameof(PreviousRecentPhotoIconTransform));
        }
        finally
        {
            _isApplyingPreviousRecentPhotoIconImageLease = false;
        }

        if (!ReferenceEquals(oldLease, value))
        {
            oldLease?.Dispose();
        }
    }

    private async Task LoadPreviousRecentPhotoIconImageAsync()
    {
        var version = Interlocked.Increment(ref _previousRecentPhotoIconImageLoadVersion);
        var photo = PreviousRecentPhoto;
        if (!IsPhotoViewerVisible || photo is null)
        {
            if (version == Volatile.Read(ref _previousRecentPhotoIconImageLoadVersion))
            {
                SetPreviousRecentPhotoIconImageLease(null);
            }

            return;
        }

        try
        {
            var lease = await _imageCache.LoadPhotoViewerBitmapAsync(
                photo.AlbumId,
                GetFullPhotoCacheFileName(photo),
                photo.DownloadUrl,
                _imageHttpClient,
                AlbumImageCacheReadMode.Eager,
                cachePriority: 0,
                photo.RotationDegrees,
                CancellationToken.None);
            if (version == Volatile.Read(ref _previousRecentPhotoIconImageLoadVersion) &&
                IsPhotoViewerVisible &&
                ReferenceEquals(photo, PreviousRecentPhoto))
            {
                SetPreviousRecentPhotoIconImageLease(lease);
            }
            else
            {
                lease.Dispose();
            }
        }
        catch
        {
            if (version == Volatile.Read(ref _previousRecentPhotoIconImageLoadVersion))
            {
                SetPreviousRecentPhotoIconImageLease(null);
            }
        }
    }

    private async Task CopyCurrentOriginalPhotoAsync(string destinationFilePath, string successVerb)
    {
        if (_selectedViewedPhoto is not { } photo)
        {
            Status = "No photo is selected.";
            return;
        }

        CancellationTokenSource? cancellation = null;
        try
        {
            IsBusy = true;
            _albumDownloadCancellation?.Cancel();
            _albumDownloadCancellation?.Dispose();
            cancellation = new CancellationTokenSource();
            _albumDownloadCancellation = cancellation;
            IsAlbumDownloadProgressVisible = true;
            AlbumDownloadProgressValue = 0;
            AlbumDownloadProgressMaximum = 1;
            AlbumDownloadProgressMessage = $"Downloading {photo.FileName}";
            AlbumDownloadProgressWarning = "";
            await using var longRunningOperation = await BeginLongRunningOperationAsync(
                LongRunningOperationKind.Download,
                "Picshare download",
                AlbumDownloadProgressMessage,
                AlbumDownloadProgressValue,
                AlbumDownloadProgressMaximum,
                cancellation.Token);
            var destinationPath = Path.GetFullPath(destinationFilePath.Trim());
            var destinationDirectoryPath = Path.GetDirectoryName(destinationPath);
            if (string.IsNullOrWhiteSpace(destinationDirectoryPath))
            {
                Status = "Choose a destination file.";
                return;
            }

            Directory.CreateDirectory(destinationDirectoryPath);
            var tempPath = Path.Combine(destinationDirectoryPath, $".{Guid.NewGuid():N}.tmp");

            try
            {
                await TransientRetryPolicy.ExecuteAsync(
                    async token =>
                    {
                        if (File.Exists(tempPath))
                        {
                            File.Delete(tempPath);
                        }

                        await using var destination = new FileStream(
                            tempPath,
                            FileMode.CreateNew,
                            FileAccess.Write,
                            FileShare.None);
                        await _imageCache.CopyOriginalToAsync(
                            photo.AlbumId,
                            GetFullPhotoCacheFileName(photo),
                            photo.DownloadUrl,
                            _imageHttpClient,
                            destination,
                            token);
                    },
                    warning => AlbumDownloadProgressWarning = warning,
                    cancellation.Token);

                File.Move(tempPath, destinationPath, overwrite: true);
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }

            if (ReferenceEquals(_albumDownloadCancellation, cancellation))
            {
                AlbumDownloadProgressValue = 1;
                AlbumDownloadProgressWarning = "";
                Status = $"{successVerb} {photo.FileName} to {destinationPath}.";
            }
        }
        catch (OperationCanceledException)
        {
            if (ReferenceEquals(_albumDownloadCancellation, cancellation))
            {
                AlbumDownloadProgressMessage = "Download cancelled.";
                AlbumDownloadProgressWarning = "";
                Status = "Download cancelled.";
            }
        }
        catch (Exception ex)
        {
            DiagnosticLogging.LogException(ex);
            if (ReferenceEquals(_albumDownloadCancellation, cancellation))
            {
                AlbumDownloadProgressWarning = "";
                Status = ex.Message;
            }
        }
        finally
        {
            if (cancellation is not null && ReferenceEquals(_albumDownloadCancellation, cancellation))
            {
                IsAlbumDownloadProgressVisible = false;
                ClearLongRunningOperation(LongRunningOperationKind.Download);
                cancellation.Dispose();
                _albumDownloadCancellation = null;
                IsBusy = false;
            }
        }
    }

    private void AddAlbumDownloadCategory(string categoryKey, string categoryName, string defaultDestination, string defaultModeId)
    {
        AlbumDownloadCategories.Add(new AlbumDownloadCategoryViewModel(
            categoryKey,
            categoryName,
            GetPhotosForCategory(categoryKey).Count(),
            defaultDestination,
            GetSafeArchiveFileName($"{CurrentAlbumTitle}_{categoryName}.zip"),
            defaultModeId));
    }

    private async Task DownloadAlbumCategoryFilesAsync(
        AlbumDownloadCategoryViewModel category,
        IReadOnlyList<AlbumPhotoViewModel> photos,
        CancellationToken cancellationToken)
    {
        await DownloadPhotoFilesAsync(
            photos,
            category.DestinationDirectoryPath,
            category.CategoryName,
            cancellationToken);
    }

    private async Task DownloadAlbumCategoryArchiveAsync(
        AlbumDownloadCategoryViewModel category,
        IReadOnlyList<AlbumPhotoViewModel> photos,
        CancellationToken cancellationToken)
    {
        await DownloadPhotoArchiveAsync(
            photos,
            category.DestinationDirectoryPath,
            category.CategoryName,
            cancellationToken);
    }

    private async Task DownloadPhotoFilesAsync(
        IReadOnlyList<AlbumPhotoViewModel> photos,
        string destinationDirectoryPath,
        string progressScope,
        CancellationToken cancellationToken)
    {
        var destinationDirectory = Path.GetFullPath(destinationDirectoryPath.Trim());
        Directory.CreateDirectory(destinationDirectory);
        var completed = 0;

        await Parallel.ForEachAsync(
            photos,
            new ParallelOptions
            {
                MaxDegreeOfParallelism = GetMaximumParallelism(),
                CancellationToken = cancellationToken
            },
            async (photo, token) =>
            {
                Dispatcher.UIThread.Post(() => AlbumDownloadProgressMessage = $"Downloading {progressScope}: {photo.FileName}");

                string destinationPath = GetAvailableDestinationPath(destinationDirectory, GetSafeDownloadFileName(photo));

                var tempPath = Path.Combine(destinationDirectory, $".{Guid.NewGuid():N}.tmp");
                try
                {
                    await TransientRetryPolicy.ExecuteAsync(
                        async retryToken =>
                        {
                            if (File.Exists(tempPath))
                            {
                                File.Delete(tempPath);
                            }

                            await using var destination = new FileStream(
                                tempPath,
                                FileMode.CreateNew,
                                FileAccess.Write,
                                FileShare.None);
                            await _imageCache.CopyOriginalToAsync(
                                photo.AlbumId,
                                GetFullPhotoCacheFileName(photo),
                                photo.DownloadUrl,
                                _imageHttpClient,
                                destination,
                                retryToken);
                        },
                        warning => Dispatcher.UIThread.Post(() => AlbumDownloadProgressWarning = warning),
                        token);

                    File.Move(tempPath, destinationPath);
                }
                finally
                {
                    if (File.Exists(tempPath))
                    {
                        File.Delete(tempPath);
                    }
                }

                var value = Interlocked.Increment(ref completed);
                Dispatcher.UIThread.Post(() => AlbumDownloadProgressValue = value);
            });
    }

    private async Task DownloadPhotoArchiveAsync(
        IReadOnlyList<AlbumPhotoViewModel> photos,
        string archiveFilePath,
        string progressScope,
        CancellationToken cancellationToken)
    {
        var archivePath = Path.GetFullPath(archiveFilePath.Trim());
        var destinationDirectory = Path.GetDirectoryName(archivePath);
        if (string.IsNullOrWhiteSpace(destinationDirectory))
        {
            throw new InvalidOperationException("Choose a destination archive file.");
        }

        Directory.CreateDirectory(destinationDirectory);
        var tempArchivePath = Path.Combine(destinationDirectory, $".{Guid.NewGuid():N}.zip.tmp");
        var entryNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            using (var archive = System.IO.Compression.ZipFile.Open(tempArchivePath, System.IO.Compression.ZipArchiveMode.Create))
            {
                foreach (var photo in photos)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    AlbumDownloadProgressMessage = $"Archiving {progressScope}: {photo.FileName}";

                    var entry = archive.CreateEntry(GetAvailableArchiveEntryName(entryNames, GetSafeDownloadFileName(photo)));
                    await using var destination = entry.Open();
                    await using var retryBuffer = PooledMemoryStreamFactory.GetStream("MainViewModel.DownloadPhotoArchiveAsync");
                    await TransientRetryPolicy.ExecuteAsync(
                        async token =>
                        {
                            retryBuffer.SetLength(0);
                            retryBuffer.Position = 0;
                            await _imageCache.CopyOriginalToAsync(
                                photo.AlbumId,
                                GetFullPhotoCacheFileName(photo),
                                photo.DownloadUrl,
                                _imageHttpClient,
                                retryBuffer,
                                token);
                        },
                        warning => AlbumDownloadProgressWarning = warning,
                        cancellationToken);
                    retryBuffer.Position = 0;
                    await retryBuffer.CopyToAsync(destination, cancellationToken);

                    AlbumDownloadProgressValue++;
                }
            }

            File.Move(tempArchivePath, archivePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempArchivePath))
            {
                File.Delete(tempArchivePath);
            }
        }
    }

    private static string GetFullPhotoCacheFileName(AlbumPhotoViewModel photo)
    {
        return $"{photo.PhotoId}-full{photo.FileExtension}";
    }

    private static string GetSafeDownloadFileName(AlbumPhotoViewModel photo)
    {
        var fileName = Path.GetFileName(photo.FileName);
        if (string.IsNullOrWhiteSpace(fileName))
        {
            fileName = $"{photo.PhotoId}{photo.FileExtension}";
        }

        var invalid = Path.GetInvalidFileNameChars();
        var sanitized = new string(fileName.Select(character => invalid.Contains(character) ? '_' : character).ToArray());
        return string.IsNullOrWhiteSpace(sanitized) ? $"{photo.PhotoId}{photo.FileExtension}" : sanitized;
    }

    private static string GetSafeArchiveFileName(string fileName)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sanitized = new string(fileName.Select(character => invalid.Contains(character) ? '_' : character).ToArray());
        return string.IsNullOrWhiteSpace(sanitized) ? "album.zip" : sanitized;
    }

    private static string GetAvailableDestinationPath(
        string destinationDirectoryPath,
        string fileName)
    {
        var targetPath = Path.Combine(destinationDirectoryPath, fileName);
        if (!File.Exists(targetPath))
        {
            return targetPath;
        }

        var extension = Path.GetExtension(fileName);
        var baseName = Path.GetFileNameWithoutExtension(fileName);
        for (var index = 1; ; index++)
        {
            targetPath = Path.Combine(destinationDirectoryPath, $"{baseName} ({index}){extension}");
            if (!File.Exists(targetPath))
            {
                return targetPath;
            }
        }
    }

    private static string GetAvailableArchiveEntryName(HashSet<string> existingNames, string fileName)
    {
        if (existingNames.Add(fileName))
        {
            return fileName;
        }

        var extension = Path.GetExtension(fileName);
        var baseName = Path.GetFileNameWithoutExtension(fileName);
        for (var index = 1; ; index++)
        {
            var candidate = $"{baseName} ({index}){extension}";
            if (existingNames.Add(candidate))
            {
                return candidate;
            }
        }
    }

    private void SetDefaultDownloadDirectory(
        IStorageFolder folder,
        Action<string> setDirectoryPath,
        string label)
    {
        var localPath = folder.TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(localPath))
        {
            Status = $"The selected {label.ToLowerInvariant()} must be a local filesystem folder.";
            return;
        }

        var fullPath = Path.GetFullPath(localPath);
        setDirectoryPath(fullPath);
        SaveLocalUserSettings();
        Status = $"{label} set to {fullPath}.";
    }

    private void SetDefaultDownloadDirectory(Action<string> setDirectoryPath, string label)
    {
        var defaultPath = GetDefaultDownloadDirectoryPath();
        setDirectoryPath(defaultPath);
        SaveLocalUserSettings();
        Status = string.IsNullOrWhiteSpace(defaultPath)
            ? $"{label} default is not available on this platform."
            : $"{label} set to default: {defaultPath}.";
    }

    private static string GetConfiguredOrDefaultDownloadDirectoryPath(string configuredPath)
    {
        return string.IsNullOrWhiteSpace(configuredPath) ? GetDefaultDownloadDirectoryPath() : configuredPath;
    }

    private static string GetDefaultDownloadDirectoryPath()
    {
        var picturesPath = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        return string.IsNullOrWhiteSpace(picturesPath) ? "" : picturesPath;
    }

    private async Task<bool> RequiresGoogleAuthorizationPromptAsync(AlbumManifest manifest, CancellationToken cancellationToken)
    {
        if (!UsesGoogleDriveBackend(manifest))
        {
            return false;
        }

        if (_googleTokenSet is null)
        {
            return true;
        }

        try
        {
            await GetGoogleAccessTokenAsync(cancellationToken);
            return false;
        }
        catch
        {
            _tokenStore.Clear();
            _googleTokenSet = null;
            IsGoogleSignedIn = false;
            OnPropertyChanged(nameof(GoogleConnectionStatus));
            return true;
        }
    }

    private async Task CompletePendingGoogleAuthorizedAlbumOpenAsync()
    {
        if (_pendingGoogleAuthorizationManifest is null)
        {
            return;
        }

        var manifest = _pendingGoogleAuthorizationManifest;
        _pendingGoogleAuthorizationManifest = null;
        IsGoogleAuthorizationRequired = false;
        GoogleAuthorizationMessage = "";
        await LoadAlbumAsync(manifest, CancellationToken.None, preferLocalFeedback: true, syncImmediately: true);
        if (_currentManifest is not null)
        {
            SaveOpenedAlbumReference(manifest, GetAlbumShareLink(manifest));
            MainTabIndex = 1;
            OpenAlbumLink = "";
            Status = $"Opened {manifest.Title} with {manifest.Photos.Count} photo(s).";
        }
    }

    private void SaveOpenedAlbumReference(AlbumManifest manifest, string link)
    {
        if (string.IsNullOrWhiteSpace(link))
        {
            return;
        }

        _lastOpenAlbumLink = link;
        var settings = CreateRecentAlbumSettings(manifest, link);
        CurrentSidebarAlbum = new RecentAlbumViewModel(settings);

        var existing = RecentAlbums
            .Where(album => !string.Equals(album.Link, link, StringComparison.Ordinal))
            .Select(album => new RecentAlbumSettings
            {
                Title = album.Title,
                Link = album.Link,
                Location = album.Location,
                OpenedAt = album.OpenedAt
            })
            .Prepend(settings)
            .Take(MaxRecentAlbumCount)
            .ToList();

        LoadRecentAlbums(existing);
        SaveAlbumOpenHistory();
        UpdateSidebarRecentAlbums();
    }

    private void ForgetOpenedAlbumReference(AlbumManifest manifest)
    {
        var link = GetAlbumShareLink(manifest);
        if (string.IsNullOrWhiteSpace(link))
        {
            return;
        }

        if (string.Equals(_lastOpenAlbumLink, link, StringComparison.Ordinal))
        {
            _lastOpenAlbumLink = "";
        }

        if (string.Equals(OpenAlbumLink, link, StringComparison.Ordinal))
        {
            OpenAlbumLink = "";
        }

        var remaining = RecentAlbums
            .Where(album => !string.Equals(album.Link, link, StringComparison.Ordinal))
            .Select(album => new RecentAlbumSettings
            {
                Title = album.Title,
                Link = album.Link,
                Location = album.Location,
                OpenedAt = album.OpenedAt
            })
            .ToList();

        LoadRecentAlbums(remaining);
        SaveAlbumOpenHistory();
    }

    private void LoadRecentAlbums(IEnumerable<RecentAlbumSettings> settings)
    {
        RecentAlbums.Clear();
        foreach (var album in settings
            .Where(album => !string.IsNullOrWhiteSpace(album.Link))
            .OrderByDescending(album => album.OpenedAt)
            .Take(MaxRecentAlbumCount))
        {
            RecentAlbums.Add(new RecentAlbumViewModel(album));
        }

        HasRecentAlbums = RecentAlbums.Count > 0;
        UpdateSidebarRecentAlbums();
    }

    private void UpdateSidebarRecentAlbums()
    {
        var currentLink = CurrentSidebarAlbum?.Link ?? "";
        SidebarRecentAlbums.Clear();
        foreach (var album in RecentAlbums.Where(album => !string.Equals(album.Link, currentLink, StringComparison.Ordinal)))
        {
            SidebarRecentAlbums.Add(album);
        }

        HasSidebarRecentAlbums = SidebarRecentAlbums.Count > 0;
    }

    private static string GetAlbumSidebarDescription(AlbumManifest manifest)
    {
        if (manifest.GoogleDrive is not null)
        {
            return $"{manifest.Author.DisplayLabel}/{manifest.Title}";
        }

        return manifest.LocalFileSystem?.RootPath ?? "";
    }

    private static RecentAlbumViewModel CreateSidebarAlbum(AlbumManifest manifest, string link)
    {
        return new RecentAlbumViewModel(CreateRecentAlbumSettings(manifest, link));
    }

    private static RecentAlbumSettings CreateRecentAlbumSettings(AlbumManifest manifest, string link)
    {
        return new RecentAlbumSettings
        {
            Title = manifest.Title,
            Link = link,
            Location = GetAlbumSidebarDescription(manifest),
            OpenedAt = DateTimeOffset.UtcNow
        };
    }

    private static string GetAlbumShareLink(AlbumManifest manifest)
    {
        return manifest.GoogleDrive is not null
            ? AlbumLinkParser.CreatePicshareLink(manifest.GoogleDrive.ManifestFileId, manifest.GoogleDrive.AlbumFolderId)
            : AlbumLinkParser.CreateLocalPicshareLink(manifest.LocalFileSystem!.ManifestFilePath);
    }

    private async Task LoadReviewerFeedbackAsync(
        AlbumManifest manifest,
        CancellationToken cancellationToken,
        bool preferLocalFeedback,
        bool syncImmediately)
    {
        var reviewerIdentity = CreateReviewerIdentity(manifest);
        if (reviewerIdentity is null)
        {
            if (UsesLocalFileSystemBackend(manifest))
            {
                Status = "Set an anonymous reviewer name in settings before opening this local album.";
                MainTabIndex = 2;
            }

            return;
        }

        ReviewerFeedbackLoadResult? result = null;
        if (preferLocalFeedback)
        {
            result = await _reviewerFeedbackService.TryLoadLocalAsync(manifest, reviewerIdentity, cancellationToken);
        }

        IReviewerFeedbackBackend? backend = null;
        if (result is null)
        {
            backend = await CreateFeedbackBackendAsync(manifest, cancellationToken);
            var deletionMarker = await backend.LoadAlbumDeletionMarkerAsync(cancellationToken);
            if (deletionMarker is not null)
            {
                if (IsCurrentReviewerAuthor(manifest))
                {
                    _currentReviewerIdentity = reviewerIdentity;
                    IsAuthorFlowVisible = true;
                    Status = "Album deletion was already started. Continuing deletion...";
                    PrepareOpenAlbumForDeletion();
                    await ExecuteAlbumDeletionAsync(manifest, reviewerIdentity, backend, cancellationToken, showProgress: true);
                }
                else
                {
                    await CloseOpenedAlbumLocallyAsync(manifest);
                    Status = "This album is being deleted by its author.";
                }

                return;
            }

            result = await _reviewerFeedbackService.LoadAsync(
                manifest,
                reviewerIdentity,
                backend,
                cancellationToken);
        }

        _currentReviewerIdentity = reviewerIdentity;
        _feedbackSession = result.Session;
        _feedbackDatabase = result.Database;
        _feedbackStatus = result.Status;
        IsFeedbackCommitted = _feedbackStatus.Status == ReviewerFeedbackStatusKind.Committed;
        IsFeedbackPassed = _feedbackStatus.Status == ReviewerFeedbackStatusKind.Passed;
        IsFeedbackLeft = _feedbackStatus.Status == ReviewerFeedbackStatusKind.Left;
        IsAuthorFlowVisible = IsCurrentReviewerAuthor(manifest);
        if (IsAuthorFlowVisible && backend is not null)
        {
            await _reviewerFeedbackService.EnsureInitialWorkflowHistoryAsync(
                manifest,
                backend,
                cancellationToken);
        }

        CanCollectFeedback = IsAuthorFlowVisible;
        CanFinalizeFeedback = IsAuthorFlowVisible;
        UpdateFeedbackControlState();

        if (result.ConcurrentRemoteUpdate)
        {
            ShowFeedbackConflictNotice();
        }

        StartFeedbackSync(syncImmediately);
    }

    private async Task ExecuteAlbumDeletionAsync(
        AlbumManifest manifest,
        FeedbackReviewerIdentity reviewer,
        IReviewerFeedbackBackend backend,
        CancellationToken cancellationToken,
        bool showProgress = false)
    {
        _activeDeletingAlbumManifest = manifest;
        if (showProgress)
        {
            _albumDeletionCancellation?.Cancel();
            _albumDeletionCancellation?.Dispose();
            _albumDeletionCancellation = new CancellationTokenSource();
            cancellationToken = _albumDeletionCancellation.Token;
            IsAlbumDeletionProgressVisible = true;
            AlbumDeletionProgressValue = 0;
            AlbumDeletionProgressMaximum = 4;
            AlbumDeletionProgressMessage = "Deleting album...";
            AlbumDeletionProgressWarning = "";
        }
        await using var longRunningOperation = showProgress
            ? await BeginLongRunningOperationAsync(
                LongRunningOperationKind.AlbumDeletion,
                "Deleting Picshare album",
                AlbumDeletionProgressMessage,
                AlbumDeletionProgressValue,
                AlbumDeletionProgressMaximum,
                cancellationToken)
            : null;

        var progress = new Progress<AlbumDeletionProgress>(progress =>
        {
            AlbumDeletionProgressMessage = progress.Message;
            AlbumDeletionProgressWarning = progress.Warning;
            AlbumDeletionProgressValue = progress.Value;
            AlbumDeletionProgressMaximum = Math.Max(1, progress.Maximum);
            Status = progress.Message;
        });

        try
        {
            await _albumDeletionService.RequestDeletionAsync(
                manifest,
                reviewer,
                backend,
                GetGoogleAccessTokenAsync,
                cancellationToken,
                progress,
                GetMaximumParallelism());

            await CloseOpenedAlbumLocallyAsync(manifest);
            Status = "Album deleted.";
        }
        finally
        {
            if (showProgress)
            {
                IsAlbumDeletionProgressVisible = false;
                AlbumDeletionProgressWarning = "";
                ClearLongRunningOperation(LongRunningOperationKind.AlbumDeletion);
                _activeDeletingAlbumManifest = null;
                _albumDeletionCancellation?.Dispose();
                _albumDeletionCancellation = null;
            }
        }
    }

    private void PrepareOpenAlbumForDeletion()
    {
        StopFeedbackSync();
        StopFlowMonitor();
        _albumDownloadCancellation?.Cancel();
        IsAlbumDownloadDialogVisible = false;
        IsAlbumDownloadProgressVisible = false;
        AlbumDownloadProgressWarning = "";

        _albumImageListLoader.Clear();
        _visibleAlbumPhotoViewport.Clear();
        ReleaseAlbumPhotoImages();
        ClosePhotoViewer();
    }

    private void ReleaseAlbumPhotoImages()
    {
        foreach (var photo in Photos)
        {
            photo.StopViewportLoad();
            photo.ReleaseCachedImage();
        }
    }

    private void ClearOpenedAlbumState()
    {
        ClearAiPhotoOperationState();
        StopFeedbackSync();
        StopFlowMonitor();
        _currentManifest = null;
        _feedbackSession = null;
        _feedbackDatabase = null;
        _feedbackStatus = null;
        _currentReviewerIdentity = null;
        ClearFeedbackUndoHistory();
        ClearSelectionHistory();
        ClearRecentPhotos();
        NotifyBookmarkStateChanged();
        AlbumWorkflowStatus = "";
        _hasCollectedFeedback = false;
        _isFeedbackFinalized = false;
        _unfrozenCollectedPhotoCount = 0;
        IsFeedbackCommitted = false;
        IsFeedbackPassed = false;
        IsFeedbackLeft = false;
        IsAuthorFlowVisible = false;
        CanCollectFeedback = false;
        IsCollectFeedbackVisible = false;
        CanStartNextRound = false;
        CanApplyRandomVerdict = false;
        CanFinalizeFeedback = false;
        CanDeleteAlbum = false;
        CurrentAlbumTitle = "";
        CurrentSidebarAlbum = null;
        FlowStatus = "";
        ClearBulkPhotoSelection();
        _albumImageListLoader.Clear();
        _visibleAlbumPhotoViewport.Clear();
        ReleaseAlbumPhotoImages();
        Photos.Clear();
        ClearCategoryRows();
        NotifyReviewTabHeadersChanged();
        SelectViewedPhoto(null);
        ClosePhotoViewer();
        ClearFlowReviewers();
        UpdateFeedbackControlState();
        UpdateCurrentPhotoActionVisibility();
    }

    private async Task CloseOpenedAlbumLocallyAsync(AlbumManifest manifest)
    {
        ForgetOpenedAlbumReference(manifest);
        ClearOpenedAlbumState();
        await _imageCache.ClearAlbumAsync(manifest.AlbumId);
    }

    private async Task ResumePendingAlbumDeletionsAsync()
    {
        try
        {
            var pendingDeletions = await _albumDeletionService.LoadPendingDeletionsAsync(CancellationToken.None);
            foreach (var pendingDeletion in pendingDeletions)
            {
                try
                {
                    var manifest = pendingDeletion.Manifest;
                    if (manifest.LocalFileSystem is not null &&
                        !Directory.Exists(manifest.LocalFileSystem.RootPath))
                    {
                        await _albumDeletionService.DeleteLocalStateAsync(manifest.AlbumId);
                        _albumDeletionService.ForgetPendingDeletion(manifest.AlbumId);
                        continue;
                    }

                    var backend = await CreateFeedbackBackendAsync(manifest, CancellationToken.None);
                    _albumDeletionCancellation?.Cancel();
                    _albumDeletionCancellation?.Dispose();
                    _albumDeletionCancellation = new CancellationTokenSource();
                    _activeDeletingAlbumManifest = manifest;
                    IsAlbumDeletionProgressVisible = true;
                    AlbumDeletionProgressValue = 0;
                    AlbumDeletionProgressMaximum = 4;
                    AlbumDeletionProgressMessage = "Deleting album...";
                    AlbumDeletionProgressWarning = "";
                    var progress = new Progress<AlbumDeletionProgress>(progress =>
                    {
                        AlbumDeletionProgressMessage = progress.Message;
                        AlbumDeletionProgressWarning = progress.Warning;
                        AlbumDeletionProgressValue = progress.Value;
                        AlbumDeletionProgressMaximum = Math.Max(1, progress.Maximum);
                        Status = progress.Message;
                    });
                    await _albumDeletionService.RequestDeletionAsync(
                        manifest,
                        pendingDeletion.RequestedBy,
                        backend,
                        GetGoogleAccessTokenAsync,
                        _albumDeletionCancellation.Token,
                        progress,
                        GetMaximumParallelism());
                    IsAlbumDeletionProgressVisible = false;
                    AlbumDeletionProgressWarning = "";
                    _activeDeletingAlbumManifest = null;
                    _albumDeletionCancellation.Dispose();
                    _albumDeletionCancellation = null;
                    ForgetOpenedAlbumReference(manifest);
                }
                catch
                {
                    IsAlbumDeletionProgressVisible = false;
                    AlbumDeletionProgressWarning = "";
                    _activeDeletingAlbumManifest = null;
                    _albumDeletionCancellation?.Dispose();
                    _albumDeletionCancellation = null;
                }
            }
        }
        catch
        {
        }
    }

    private void ApplyFeedbackDatabaseToPhotos()
    {
        foreach (var photo in Photos)
        {
            photo.Category = _feedbackDatabase is not null &&
                _feedbackDatabase.PhotoCategories.TryGetValue(photo.PhotoId, out var category)
                    ? category
                    : "";
            photo.IsFrozen = _feedbackDatabase?.FrozenPhotoIds.Contains(photo.PhotoId) == true;
            photo.RotationDegrees = _feedbackDatabase is not null &&
                _feedbackDatabase.PhotoRotations.TryGetValue(photo.PhotoId, out var rotation)
                    ? NormalizeRotationDegrees(rotation)
                    : 0;
            photo.HasKnownOrientation = _feedbackDatabase?.PhotoRotations.ContainsKey(photo.PhotoId) == true;
            photo.Score = _feedbackDatabase is not null &&
                _feedbackDatabase.PhotoScores.TryGetValue(photo.PhotoId, out var score)
                    ? score
                    : 0;
        }

        _hasCollectedFeedback = _feedbackDatabase?.HasCollectedFeedback == true;
        _isFeedbackFinalized = _feedbackDatabase?.IsFinalized == true;
        _unfrozenCollectedPhotoCount = _hasCollectedFeedback
            ? Photos.Count(photo => !photo.IsFrozen)
            : 0;
        UpdateAlbumWorkflowStatus();

        ApplyDuplicateGroupsToPhotos();
        RebuildCategoryRows();
        if (_selectedViewedPhoto is not null)
        {
            PhotoViewerRotationDegrees = _selectedViewedPhoto.RotationDegrees;
        }

        NotifyBookmarkStateChanged();
    }

    private void ApplyDuplicateGroupsToPhotos()
    {
        _duplicateGroupsById.Clear();
        foreach (var photo in Photos)
        {
            photo.IsDuplicateGroupMain = false;
            photo.DuplicateGroupId = "";
            photo.DuplicateGroupCount = 0;
            photo.DuplicateStackPhoto = null;
            photo.IsBestInDuplicateGroup = false;
        }

        if (_feedbackDatabase is null)
        {
            return;
        }

        var photosById = Photos.ToDictionary(photo => photo.PhotoId, StringComparer.Ordinal);
        foreach (var group in _feedbackDatabase.DuplicateGroups)
        {
            var members = group.PhotoIds
                .Distinct(StringComparer.Ordinal)
                .Select(photoId => photosById.TryGetValue(photoId, out var photo) ? photo : null)
                .OfType<AlbumPhotoViewModel>()
                .ToList();
            if (members.Count < 2)
            {
                continue;
            }

            var groupId = string.IsNullOrWhiteSpace(group.Id) ? Guid.NewGuid().ToString("N") : group.Id;
            var bestPhoto = members.FirstOrDefault(photo => string.Equals(photo.PhotoId, group.BestPhotoId, StringComparison.Ordinal));
            var mainPhoto = bestPhoto ?? members[0];
            var orderedMembers = new[] { mainPhoto }
                .Concat(members.Where(photo => !ReferenceEquals(photo, mainPhoto)))
                .ToList();
            _duplicateGroupsById[groupId] = orderedMembers;
            var category = GetHighestPriorityCategory(members.Select(photo => photo.Category));
            foreach (var member in members)
            {
                member.DuplicateGroupId = groupId;
                member.DuplicateGroupCount = members.Count;
                member.DuplicateStackPhoto = mainPhoto;
                member.IsBestInDuplicateGroup = ReferenceEquals(member, bestPhoto);
                member.Category = category;
            }

            mainPhoto.IsDuplicateGroupMain = true;
        }
    }

    private void ApplyFeedbackStatus()
    {
        IsFeedbackCommitted = _feedbackStatus?.Status == ReviewerFeedbackStatusKind.Committed;
        IsFeedbackPassed = _feedbackStatus?.Status == ReviewerFeedbackStatusKind.Passed;
        IsFeedbackLeft = _feedbackStatus?.Status == ReviewerFeedbackStatusKind.Left;
    }

    private void RebuildCategoryRows()
    {
        ClearCategoryRows();
        var visiblePhotos = OrderPhotosForCurrentWorkflow(GetVisiblePhotos()).ToList();
        var picturesPerRow = NormalizeNumberOfPicturesPerRow(NumberOfPicturesPerRow);
        AddGroups(UncategorizedPhotoGroups, visiblePhotos.Where(photo => string.IsNullOrWhiteSpace(photo.Category)), picturesPerRow);
        AddGroups(NicePhotoGroups, visiblePhotos.Where(photo => string.Equals(photo.Category, "nice", StringComparison.Ordinal)), picturesPerRow);
        AddGroups(OkPhotoGroups, visiblePhotos.Where(photo => string.Equals(photo.Category, "ok", StringComparison.Ordinal)), picturesPerRow);
        AddGroups(TrashPhotoGroups, visiblePhotos.Where(photo => string.Equals(photo.Category, "trash", StringComparison.Ordinal)), picturesPerRow);
        AddGroups(UnresolvedDuplicatePhotoGroups, GetUnresolvedDuplicatePhotos(), picturesPerRow);
        NotifyReviewTabHeadersChanged();
        UpdateFeedbackControlState();
        UpdateBulkPhotoSelectionState();
    }

    private void ClearCategoryRows()
    {
        UncategorizedPhotoGroups.Clear();
        NicePhotoGroups.Clear();
        OkPhotoGroups.Clear();
        TrashPhotoGroups.Clear();
        UnresolvedDuplicatePhotoGroups.Clear();
    }

    private void NotifyReviewTabHeadersChanged()
    {
        OnPropertyChanged(nameof(UncategorizedTabHeader));
        OnPropertyChanged(nameof(NiceTabHeader));
        OnPropertyChanged(nameof(OkTabHeader));
        OnPropertyChanged(nameof(TrashTabHeader));
        OnPropertyChanged(nameof(UnresolvedDuplicatesTabHeader));
        OnPropertyChanged(nameof(HasUnresolvedDuplicatePhotos));
    }

    private static void AddGroups(ObservableCollection<object> groups, IEnumerable<AlbumPhotoViewModel> photos, int picturesPerRow)
    {
        var materialized = photos.ToList();
        AddGroup(groups, "Uncommitted", materialized.Where(photo => !photo.IsFrozen), picturesPerRow);
        AddGroup(groups, "Committed", materialized.Where(photo => photo.IsFrozen), picturesPerRow);
    }

    private static void AddGroup(
        ObservableCollection<object> groups,
        string header,
        IEnumerable<AlbumPhotoViewModel> photos,
        int picturesPerRow)
    {
        var materialized = photos.ToList();
        if (materialized.Count == 0)
        {
            return;
        }

        groups.Add(new AlbumPhotoGroupHeaderViewModel(header));
        foreach (var row in materialized.Chunk(picturesPerRow))
        {
            groups.Add(new AlbumPhotoRowViewModel(header, row));
        }
    }

    private void ClearFlowReviewers()
    {
        CommittedReviewers.Clear();
        PassedReviewers.Clear();
        LeftReviewers.Clear();
        InProgressReviewers.Clear();
        WorkflowHistory.Clear();
        OnPropertyChanged(nameof(CommittedReviewersHeader));
        OnPropertyChanged(nameof(PassedReviewersHeader));
        OnPropertyChanged(nameof(LeftReviewersHeader));
        OnPropertyChanged(nameof(InProgressReviewersHeader));
        OnPropertyChanged(nameof(WorkflowHistoryHeader));
    }

    private void StartFeedbackSync(bool syncImmediately = false)
    {
        StopFeedbackSync();
        _feedbackSyncCancellation = new CancellationTokenSource();
        _ = RunFeedbackSyncLoopAsync(_feedbackSyncCancellation.Token);
        if (syncImmediately)
        {
            WakeFeedbackSync();
        }
    }

    private void StopFeedbackSync()
    {
        _feedbackSyncCancellation?.Cancel();
        _feedbackSyncCancellation?.Dispose();
        _feedbackSyncCancellation = null;
    }

    private async Task RunFeedbackSyncLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                await _feedbackSyncWake.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
                await SyncFeedbackAsync(cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void WakeFeedbackSync()
    {
        _feedbackSyncWake.Release();
    }

    private async Task SyncFeedbackAsync(CancellationToken cancellationToken = default)
    {
        if (_feedbackSession is null || _feedbackDatabase is null)
        {
            return;
        }

        if (!await _feedbackSyncGate.WaitAsync(0, cancellationToken))
        {
            return;
        }

        try
        {
            ReviewerFeedbackSyncResult? result = null;
            var completed = await TransientRetryPolicy.TryExecuteAsync(
                async token =>
                {
                    var backend = await CreateFeedbackBackendAsync(token);
                    result = await _reviewerFeedbackService.SyncAsync(
                        _feedbackSession,
                        _feedbackDatabase,
                        backend,
                        token);
                },
                maximumAttempts: 3,
                cancellationToken);
            if (!completed || result is null)
            {
                return;
            }

            if (result.RemoteWon)
            {
                _feedbackDatabase = result.Database;
                _feedbackStatus = result.Status ?? _feedbackStatus;
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    ClearFeedbackUndoHistory();
                    ApplyFeedbackDatabaseToPhotos();
                    ApplyFeedbackStatus();
                    UpdateFeedbackControlState();
                    UpdateCurrentPhotoActionVisibility();
                    if (result.LocalDirtyBeforeSync)
                    {
                        ShowFeedbackConflictNotice();
                    }
                });
            }
            else if (result.Status is not null && !Equals(_feedbackStatus?.Status, result.Status.Status))
            {
                _feedbackStatus = result.Status;
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    ApplyFeedbackStatus();
                    UpdateFeedbackControlState();
                    UpdateCurrentPhotoActionVisibility();
                });
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            DiagnosticLogging.LogException(ex);
            if (!TransientRetryPolicy.IsTransient(ex, cancellationToken))
            {
                await Dispatcher.UIThread.InvokeAsync(() => Status = $"Feedback sync failed: {ex.Message}");
            }
        }
        finally
        {
            _feedbackSyncGate.Release();
        }
    }

    public void SetActiveReviewTab(string tabId)
    {
        var previousTabId = _activeReviewTabId;
        _activeReviewTabId = string.IsNullOrWhiteSpace(tabId) ? UncategorizedReviewTabId : tabId;
        _isFlowTabActive = string.Equals(_activeReviewTabId, FlowReviewTabId, StringComparison.Ordinal);
        if (!string.Equals(previousTabId, _activeReviewTabId, StringComparison.Ordinal))
        {
            NotifyReviewTabStateChanged();
        }

        UpdateBulkPhotoSelectionState();
        if (_isFlowTabActive && IsAuthorFlowVisible)
        {
            StartFlowMonitor();
        }
        else
        {
            StopFlowMonitor();
        }
    }

    private void NotifyReviewTabStateChanged()
    {
        OnPropertyChanged(nameof(ActiveReviewTabId));
        OnPropertyChanged(nameof(IsUncategorizedReviewTabSelected));
        OnPropertyChanged(nameof(IsNiceReviewTabSelected));
        OnPropertyChanged(nameof(IsOkReviewTabSelected));
        OnPropertyChanged(nameof(IsTrashReviewTabSelected));
        OnPropertyChanged(nameof(IsUnresolvedDuplicatesReviewTabSelected));
        OnPropertyChanged(nameof(IsFlowReviewTabSelected));
        OnPropertyChanged(nameof(IsFooterTodoActionVisible));
        OnPropertyChanged(nameof(IsFooterNiceActionVisible));
        OnPropertyChanged(nameof(IsFooterOkActionVisible));
        OnPropertyChanged(nameof(IsImageListFooterVisible));
    }

    private void StartFlowMonitor()
    {
        if (_flowMonitorCancellation is not null)
        {
            return;
        }

        _flowMonitorCancellation = new CancellationTokenSource();
        _ = RunFlowMonitorAsync(_flowMonitorCancellation.Token);
    }

    private void StopFlowMonitor()
    {
        _flowMonitorCancellation?.Cancel();
        _flowMonitorCancellation?.Dispose();
        _flowMonitorCancellation = null;
    }

    private async Task RunFlowMonitorAsync(CancellationToken cancellationToken)
    {
        try
        {
            await RefreshFlowAsync(cancellationToken);
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                await RefreshFlowAsync(cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task RefreshFlowAsync(CancellationToken cancellationToken)
    {
        if (_currentManifest is null || !IsAuthorFlowVisible)
        {
            return;
        }

        try
        {
            var previousFlowStatus = FlowStatus;
            ReviewerFeedbackFlowSnapshot? flow = null;
            var completed = await TransientRetryPolicy.TryExecuteAsync(
                async token =>
                {
                    var backend = await CreateFeedbackBackendAsync(_currentManifest, token);
                    flow = await _reviewerFeedbackService.LoadFeedbackFlowAsync(backend, token);
                },
                maximumAttempts: 3,
                cancellationToken);
            if (!completed || flow is null)
            {
                await Dispatcher.UIThread.InvokeAsync(() => FlowStatus = previousFlowStatus);
                return;
            }

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                ClearFlowReviewers();
                foreach (var reviewer in flow.Committed)
                {
                    CommittedReviewers.Add(new ReviewerFeedbackFlowItemViewModel(reviewer));
                }

                foreach (var reviewer in flow.Passed)
                {
                    PassedReviewers.Add(new ReviewerFeedbackFlowItemViewModel(reviewer));
                }

                foreach (var reviewer in flow.Left)
                {
                    LeftReviewers.Add(new ReviewerFeedbackFlowItemViewModel(reviewer));
                }

                var finalizedInProgress = _isFeedbackFinalized
                    ? flow.InProgress.Concat(flow.Committed).Concat(flow.Passed)
                    : flow.InProgress;

                foreach (var reviewer in finalizedInProgress)
                {
                    InProgressReviewers.Add(new ReviewerFeedbackFlowItemViewModel(reviewer));
                }

                foreach (var entry in flow.History)
                {
                    WorkflowHistory.Add(new WorkflowHistoryEntryViewModel(entry));
                }

                OnPropertyChanged(nameof(CommittedReviewersHeader));
                OnPropertyChanged(nameof(PassedReviewersHeader));
                OnPropertyChanged(nameof(LeftReviewersHeader));
                OnPropertyChanged(nameof(InProgressReviewersHeader));
                OnPropertyChanged(nameof(WorkflowHistoryHeader));
                UpdateFeedbackControlState();
                FlowStatus = flow.Committed.Count == 0 && flow.Passed.Count == 0 && flow.Left.Count == 0 && flow.InProgress.Count == 0 && flow.History.Count == 0
                    ? "No reviewer activity yet."
                    : "";
            });
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            DiagnosticLogging.LogException(ex);
            if (!TransientRetryPolicy.IsTransient(ex, cancellationToken))
            {
                await Dispatcher.UIThread.InvokeAsync(() => FlowStatus = $"Flow refresh failed: {ex.Message}");
            }
        }
    }

    private void ShowFeedbackConflictNotice()
    {
        FeedbackConflictMessage = "The feedback has been updated concurrently. Remote feedback was loaded.";
        IsFeedbackConflictNoticeVisible = true;
    }

    private void SelectViewedPhoto(AlbumPhotoViewModel? photo)
    {
        if (!ReferenceEquals(_selectedViewedPhoto, photo)) ClosePhotoProperties();
        var oldPriorityPhotos = IsPhotoViewerVisible
            ? GetPhotoViewerPriorityPhotos()
            : [];

        if (_selectedViewedPhoto is not null)
        {
            _selectedViewedPhoto.IsSelectedForViewing = false;
        }

        _selectedViewedPhoto = photo;
        _selectedViewedPhotoSourceCategory = photo?.Category ?? "";
        _selectedViewedPhotoSourceReviewTabId = _activeReviewTabId;

        if (_selectedViewedPhoto is not null)
        {
            _selectedViewedPhoto.IsSelectedForViewing = true;
        }

        var nextDuplicateStripPhotos = new List<AlbumPhotoViewModel>();
        if (_selectedViewedPhoto is not null &&
            !string.IsNullOrWhiteSpace(_selectedViewedPhoto.DuplicateGroupId) &&
            _duplicateGroupsById.TryGetValue(_selectedViewedPhoto.DuplicateGroupId, out var members))
        {
            nextDuplicateStripPhotos.AddRange(members);
        }

        PhotoViewerDuplicatePhotos.Clear();
        foreach (var member in nextDuplicateStripPhotos)
        {
            PhotoViewerDuplicatePhotos.Add(member);
        }
        UpdatePhotoViewerDuplicateStripImageSize();

        if (IsPhotoViewerVisible)
        {
            if (_selectedViewedPhoto is not null)
            {
                _albumImageListLoader.UpdateFullImageWarmup(
                    _selectedViewedPhoto,
                    GetPhotoViewerWarmupNavigationPhotos(),
                    PhotoViewerDuplicatePhotos.ToList());
            }
            else
            {
                _albumImageListLoader.ClearFullImageWarmup();
            }

            var newPriorityPhotos = GetPhotoViewerPriorityPhotos();
            _albumImageListLoader.ClearPriorityPhotos();
            foreach (var priorityPhoto in newPriorityPhotos)
            {
                _albumImageListLoader.AddPriorityPhoto(priorityPhoto);
            }

            var listViewportPhotos = _albumImageListLoader.GetListViewportPhotosSnapshot().ToHashSet();
            foreach (var oldPriorityPhoto in oldPriorityPhotos.Except(newPriorityPhotos).Where(photo => !listViewportPhotos.Contains(photo)))
            {
                oldPriorityPhoto.ReleaseCachedImage();
            }
        }

        UpdateCurrentPhotoActionVisibility();
        NotifyBookmarkStateChanged();
    }

    private IReadOnlyList<AlbumPhotoViewModel> GetPhotoViewerWarmupNavigationPhotos()
    {
        return _selectedViewedPhoto is null
            ? []
            : GetPhotosForReviewTab(_selectedViewedPhotoSourceReviewTabId).ToList();
    }

    private void UpdatePhotoViewerDuplicateStripImageSize()
    {
        var photos = PhotoViewerDuplicatePhotos.ToList();
        var size = photos
            .Where(photo => photo.OriginalWidth > 0 && photo.OriginalHeight > 0)
            .GroupBy(photo => (photo.OriginalWidth, photo.OriginalHeight))
            .MaxBy(group => group.Count())?
            .Key;

        var width = size is { OriginalWidth: > 0, OriginalHeight: > 0 }
            ? PhotoViewerDuplicateStripImageHeight * size.Value.OriginalWidth / size.Value.OriginalHeight
            : GetFallbackPhotoViewerDuplicateStripImageWidth();
        width = Math.Clamp(Math.Round(width), 24, 180);

        foreach (var photo in photos)
        {
            photo.DuplicateStripImageWidth = width;
        }
    }

    private double GetFallbackPhotoViewerDuplicateStripImageWidth()
    {
        var size = _currentManifest?.Size;
        var width = size is { Width: > 0, Height: > 0 }
            ? PhotoViewerDuplicateStripImageHeight * size.Width / size.Height
            : PhotoViewerDuplicateStripImageHeight * DefaultAlbumImageWidth / DefaultAlbumImageHeight;
        return width;
    }

    private void UpdateCurrentPhotoActionVisibility()
    {
        var category = _selectedViewedPhoto?.Category ?? "";
        ShouldShowCurrentPhotoUncategorizedAction = !string.IsNullOrWhiteSpace(category);
        ShouldShowCurrentPhotoNiceAction = !string.Equals(category, "nice", StringComparison.Ordinal);
        ShouldShowCurrentPhotoOkAction = !string.Equals(category, "ok", StringComparison.Ordinal);
        ShouldShowCurrentPhotoTrashAction = !string.Equals(category, "trash", StringComparison.Ordinal);
        var canChangeCurrentPhoto = CanModifyFeedback && _selectedViewedPhoto?.IsFrozen != true;
        CanMarkCurrentPhotoUncategorized = canChangeCurrentPhoto && ShouldShowCurrentPhotoUncategorizedAction;
        CanMarkCurrentPhotoNice = canChangeCurrentPhoto && ShouldShowCurrentPhotoNiceAction;
        CanMarkCurrentPhotoOk = canChangeCurrentPhoto && ShouldShowCurrentPhotoOkAction;
        CanMarkCurrentPhotoTrash = canChangeCurrentPhoto && ShouldShowCurrentPhotoTrashAction;
        CanShowCurrentPhotoTrashAction = ShouldShowCurrentPhotoTrashAction;
        CanNavigatePhotoViewerCategory = _selectedViewedPhoto is not null && GetPhotosForReviewTab(_selectedViewedPhotoSourceReviewTabId).Any();
        CanDownloadCurrentPhoto = _selectedViewedPhoto is not null;
        CanRemoveCurrentPhotoFromDuplicates = _selectedViewedPhoto is not null &&
            !string.IsNullOrWhiteSpace(_selectedViewedPhoto.DuplicateGroupId);
        CanMarkCurrentPhotoSameAsPrevious = canChangeCurrentPhoto && CanOpenPreviousRecentPhoto;
        IsCurrentPhotoBestInDuplicateGroup = _selectedViewedPhoto?.IsBestInDuplicateGroup == true;
        OnPropertyChanged(nameof(IsCurrentPhotoInDuplicateGroup));
        OnPropertyChanged(nameof(CanShowCurrentPhotoSameAsPreviousMenuItem));
        UpdatePhotoViewerDuplicateStripVisibility();
        NotifyCurrentPhotoScoreStateChanged();
        MarkCurrentPhotoSameAsPreviousCommand.NotifyCanExecuteChanged();
    }

    private void UpdatePhotoViewerDuplicateStripVisibility()
    {
        IsPhotoViewerDuplicateStripVisible = IsPhotoViewerActionsVisible && CanRemoveCurrentPhotoFromDuplicates;
        NotifyCurrentPhotoScoreStateChanged();
    }

    private async ValueTask<ILongRunningOperationScope> BeginLongRunningOperationAsync(
        LongRunningOperationKind kind,
        string title,
        string message,
        int value,
        int maximum,
        CancellationToken cancellationToken)
    {
        var scope = await LongRunningOperationHost.Current.BeginAsync(
            kind,
            title,
            message,
            value,
            maximum,
            cancellationToken);

        if ((kind is LongRunningOperationKind.AiRotation or LongRunningOperationKind.AiDuplicateDetection or LongRunningOperationKind.AiDuplicateResolution) && cancellationToken.IsCancellationRequested)
        {
            await scope.DisposeAsync();
            cancellationToken.ThrowIfCancellationRequested();
        }

        switch (kind)
        {
            case LongRunningOperationKind.AlbumOpen:
                _albumOpenLongRunningOperationId = scope.OperationId;
                break;
            case LongRunningOperationKind.AlbumCreation:
            case LongRunningOperationKind.AlbumCreationCancellation:
                _albumCreationLongRunningOperationId = scope.OperationId;
                break;
            case LongRunningOperationKind.AlbumDeletion:
            case LongRunningOperationKind.AlbumDeletionCancellation:
                _albumDeletionLongRunningOperationId = scope.OperationId;
                break;
            case LongRunningOperationKind.Download:
                _albumDownloadLongRunningOperationId = scope.OperationId;
                break;
            case LongRunningOperationKind.AiDuplicateDetection:
            case LongRunningOperationKind.AiRotation:
            case LongRunningOperationKind.AiDuplicateResolution:
                _aiPhotoLongRunningOperationId = scope.OperationId;
                break;
        }

        return scope;
    }

    private void UpdateLongRunningOperation(
        Guid? operationId,
        LongRunningOperationKind kind,
        string title,
        string message,
        int value,
        int maximum)
    {
        if (operationId is not { } id)
        {
            return;
        }

        LongRunningOperationHost.Current.Update(new LongRunningOperationInfo(
            id,
            kind,
            title,
            message,
            value,
            Math.Max(1, maximum)));
    }

    private void ClearLongRunningOperation(LongRunningOperationKind kind)
    {
        switch (kind)
        {
            case LongRunningOperationKind.AlbumOpen:
                _albumOpenLongRunningOperationId = null;
                break;
            case LongRunningOperationKind.AlbumCreation:
            case LongRunningOperationKind.AlbumCreationCancellation:
                _albumCreationLongRunningOperationId = null;
                break;
            case LongRunningOperationKind.AlbumDeletion:
            case LongRunningOperationKind.AlbumDeletionCancellation:
                _albumDeletionLongRunningOperationId = null;
                break;
            case LongRunningOperationKind.Download:
                _albumDownloadLongRunningOperationId = null;
                break;
            case LongRunningOperationKind.AiDuplicateDetection:
            case LongRunningOperationKind.AiRotation:
            case LongRunningOperationKind.AiDuplicateResolution:
                _aiPhotoLongRunningOperationId = null;
                break;
        }
    }

    private void NotifyCurrentPhotoScoreStateChanged()
    {
        OnPropertyChanged(nameof(IsCurrentPhotoScoreVisible));
        OnPropertyChanged(nameof(CurrentPhotoScoreText));
    }

    private void UpdateBulkPhotoSelectionState()
    {
        NotifyAiDuplicateAvailability();
        var selectedPhotos = GetSelectedPhotos().ToList();
        if (selectedPhotos.Count > 0 && _lastBulkSelectedPhotoCount == 0)
        {
            _isBulkPhotoActionPanelCollapsed = false;
        }

        SelectedPhotoCount = selectedPhotos.Count;
        IsBulkPhotoActionPanelVisible = !_isFlowTabActive &&
            (selectedPhotos.Count > 0
                ? !_isBulkPhotoActionPanelCollapsed
                : _isBulkPhotoActionPanelPinned);
        BulkSelectionStatus = $"{selectedPhotos.Count} selected";
        ShouldShowSelectedPhotosUncategorizedAction =
            selectedPhotos.Count > 0 &&
            selectedPhotos.All(photo => !string.IsNullOrWhiteSpace(photo.Category));
        ShouldShowSelectedPhotosNiceAction =
            selectedPhotos.Count > 0 &&
            selectedPhotos.All(photo => !string.Equals(photo.Category, "nice", StringComparison.Ordinal));
        ShouldShowSelectedPhotosOkAction =
            selectedPhotos.Count > 0 &&
            selectedPhotos.All(photo => !string.Equals(photo.Category, "ok", StringComparison.Ordinal));
        ShouldShowSelectedPhotosTrashAction =
            selectedPhotos.Count > 0 &&
            selectedPhotos.All(photo => !string.Equals(photo.Category, "trash", StringComparison.Ordinal));

        CanMarkSelectedPhotosUncategorized = CanApplyBulkCategory("", selectedPhotos);
        CanMarkSelectedPhotosNice = CanApplyBulkCategory("nice", selectedPhotos);
        CanMarkSelectedPhotosOk = CanApplyBulkCategory("ok", selectedPhotos);
        CanMarkSelectedPhotosTrash = CanApplyBulkCategory("trash", selectedPhotos);
        CanShowSelectedPhotosTrashAction = ShouldShowSelectedPhotosTrashAction;
        CanDownloadSelectedPhotos = selectedPhotos.Count > 0;
        CanRotateSelectedPhotos = selectedPhotos.Count > 0;
        var selectedPhotosWithDuplicateMembers = selectedPhotos
            .SelectMany(GetDuplicateGroupMembers)
            .Distinct()
            .ToList();
        CanMarkSelectedPhotosAsDuplicates = selectedPhotosWithDuplicateMembers.Count >= 2 &&
            CanModifyFeedback &&
            selectedPhotosWithDuplicateMembers.All(photo => !photo.IsFrozen);
        _lastBulkSelectedPhotoCount = selectedPhotos.Count;
        OnPropertyChanged(nameof(IsBulkPhotoActionPanelToggleVisible));
        OnPropertyChanged(nameof(IsImageListFooterVisible));
        OnPropertyChanged(nameof(SelectedPhotoCountText));
        OnPropertyChanged(nameof(CanClearSelection));
        ClearSelectedPhotosCommand.NotifyCanExecuteChanged();
        NotifyAlbumHeaderActionStateChanged();
        NotifySelectionHistoryStateChanged();
        NotifyBookmarkStateChanged();
    }

    private void NotifyAlbumHeaderActionStateChanged()
    {
        OnPropertyChanged(nameof(IsAlbumHeaderActionsVisible));
        OnPropertyChanged(nameof(IsOpenAlbumHeaderActionsVisible));
        OnPropertyChanged(nameof(IsOpenAlbumWorkflowStatusVisible));
        OnPropertyChanged(nameof(IsCommitFeedbackMenuItemVisible));
        OnPropertyChanged(nameof(CommitFeedbackMenuComment));
        OnPropertyChanged(nameof(HasCommitFeedbackMenuComment));
    }

    private bool CanApplyBulkCategory(string category, IReadOnlyList<AlbumPhotoViewModel> selectedPhotos)
    {
        if (selectedPhotos.Count == 0 || !CanModifyFeedback)
        {
            return false;
        }

        var actionPhotos = selectedPhotos
            .SelectMany(GetDuplicateGroupMembers)
            .Distinct()
            .ToList();

        return actionPhotos.All(photo =>
            !photo.IsFrozen) &&
            actionPhotos.Any(photo => CanChangePhotoCategory(photo, category));
    }

    private static bool CanChangePhotoCategory(AlbumPhotoViewModel photo, string category)
    {
        return string.IsNullOrWhiteSpace(category)
            ? !string.IsNullOrWhiteSpace(photo.Category)
            : !string.Equals(photo.Category, category, StringComparison.Ordinal);
    }

    private void UpdateFeedbackControlState()
    {
        UpdateAlbumWorkflowStatus();
        var hasTerminalFeedbackState = IsFeedbackCommitted || IsFeedbackPassed || IsFeedbackLeft;
        IsStandardFeedbackActionsVisible = !_isFeedbackFinalized;
        CanLeaveFeedback = _feedbackSession is not null && !IsAuthorFlowVisible && !IsFeedbackLeft;
        IsLeaveFeedbackVisible = _isFeedbackFinalized && CanLeaveFeedback;
        IsLeaveFeedbackMenuItemVisible = !_isFeedbackFinalized && CanLeaveFeedback;
        CanUseAlbumMoreMenu = Photos.Count > 0 || IsLeaveFeedbackMenuItemVisible;
        CanModifyFeedback = _feedbackSession is not null && !hasTerminalFeedbackState && !_hasCollectedFeedback && !_isFeedbackFinalized;
        CanPassFeedback = _feedbackSession is not null && !hasTerminalFeedbackState && !_hasCollectedFeedback && !_isFeedbackFinalized;
        IsCollectFeedbackVisible = IsAuthorFlowVisible && !_hasCollectedFeedback && CommittedReviewers.Count > 0;
        CanCollectFeedback = IsCollectFeedbackVisible;
        CanApplyRandomVerdict = IsAuthorFlowVisible &&
            _hasCollectedFeedback &&
            !_isFeedbackFinalized &&
            GetMissingCommittedNicePhotoCount() > 0 &&
            GetUncommittedPhotoCount() >= GetMissingCommittedNicePhotoCount();
        CanFinalizeFeedback = IsAuthorFlowVisible && !_isFeedbackFinalized && IsTargetNicePhotoCountAchieved();
        CanStartNextRound = IsAuthorFlowVisible && !_isFeedbackFinalized && _unfrozenCollectedPhotoCount > 0;
        CanDeleteAlbum = IsAuthorFlowVisible && _currentManifest is not null;
        IsRegularFlowVisible = IsAuthorFlowVisible && !_isFeedbackFinalized;
        IsFinalizedFlowVisible = IsAuthorFlowVisible && _isFeedbackFinalized;
        NotifyFeedbackUndoStateChanged();
        FinalizedFeedbackMessage = _isFeedbackFinalized
            ? IsAuthorFlowVisible
                ? "The album has been finalized."
                : "The album has been finalized. Please leave when you are ready, so the author can safely delete the album."
            : "";
        if (_feedbackSession is null)
        {
            CanCommitFeedback = false;
            CanPassFeedback = false;
            CanLeaveFeedback = false;
            IsLeaveFeedbackVisible = false;
            IsLeaveFeedbackMenuItemVisible = false;
            CommitFeedbackStatus = "";
            NotifyAlbumHeaderActionStateChanged();
            UpdateBulkPhotoSelectionState();
            return;
        }

        if (_isFeedbackFinalized)
        {
            CanCommitFeedback = false;
            CommitFeedbackStatus = IsFeedbackLeft ? "you left the album" : "album finalized";
            NotifyAlbumHeaderActionStateChanged();
            UpdateBulkPhotoSelectionState();
            return;
        }

        if (IsFeedbackCommitted)
        {
            CanCommitFeedback = false;
            CommitFeedbackStatus = "feedback sent";
            NotifyAlbumHeaderActionStateChanged();
            UpdateBulkPhotoSelectionState();
            return;
        }

        if (IsFeedbackPassed)
        {
            CanCommitFeedback = false;
            CommitFeedbackStatus = "feedback passed";
            NotifyAlbumHeaderActionStateChanged();
            UpdateBulkPhotoSelectionState();
            return;
        }

        if (_hasCollectedFeedback)
        {
            CanCommitFeedback = false;
            CommitFeedbackStatus = "feedback collected";
            NotifyAlbumHeaderActionStateChanged();
            UpdateBulkPhotoSelectionState();
            return;
        }

        var visiblePhotos = GetVisiblePhotos().ToList();
        var uncategorizedCount = visiblePhotos.Count(photo => !photo.IsFrozen && string.IsNullOrWhiteSpace(photo.Category));
        var niceCount = visiblePhotos.Count(photo => string.Equals(photo.Category, "nice", StringComparison.Ordinal));
        var targetNiceCount = _currentManifest?.TargetNicePhotoCount ?? Math.Max(0, TargetNicePhotoCount);

        if (niceCount != targetNiceCount)
        {
            CanCommitFeedback = false;
            CommitFeedbackStatus = $"expecting {targetNiceCount} nice pictures";
            NotifyAlbumHeaderActionStateChanged();
            UpdateBulkPhotoSelectionState();
            return;
        }

        if (uncategorizedCount > 0)
        {
            CanCommitFeedback = false;
            CommitFeedbackStatus = $"{uncategorizedCount} Todo pictures left";
            NotifyAlbumHeaderActionStateChanged();
            UpdateBulkPhotoSelectionState();
            return;
        }        

        CanCommitFeedback = true;
        CommitFeedbackStatus = "ready to send";
        NotifyAlbumHeaderActionStateChanged();
        UpdateBulkPhotoSelectionState();
    }

    private void UpdateAlbumWorkflowStatus()
    {
        if (_currentManifest is null || _feedbackDatabase is null)
        {
            AlbumWorkflowStatus = "";
            return;
        }

        if (_feedbackDatabase.IsFinalized)
        {
            AlbumWorkflowStatus = "finalization";
            return;
        }

        var roundNumber = Math.Max(1, _feedbackDatabase.RoundNumber);
        if (!_feedbackDatabase.HasCollectedFeedback)
        {
            AlbumWorkflowStatus = $"round {roundNumber} is in progress";
            return;
        }

        AlbumWorkflowStatus = _feedbackDatabase.RoundUncategorizedBefore is { } before &&
            _feedbackDatabase.RoundUncategorizedAfter is { } after
                ? $"round {roundNumber} has finished: {before} -> {after} Todo"
                : $"round {roundNumber} has finished";
    }

    private bool IsTargetNicePhotoCountAchieved()
    {
        return GetMissingCommittedNicePhotoCount() == 0;
    }

    private int GetMissingCommittedNicePhotoCount()
    {
        var targetNiceCount = _currentManifest?.TargetNicePhotoCount ?? Math.Max(0, TargetNicePhotoCount);
        return Math.Max(0, targetNiceCount - GetCommittedNicePhotoCount());
    }

    private int GetCommittedNicePhotoCount()
    {
        return Photos.Count(photo =>
            photo.IsFrozen &&
            string.Equals(photo.Category, "nice", StringComparison.Ordinal));
    }

    private int GetUncommittedPhotoCount()
    {
        return Photos.Count(photo => !photo.IsFrozen);
    }

    private async Task MovePhotoViewerInCategoryAsync(int offset)
    {
        if (_selectedViewedPhoto is null)
        {
            return;
        }

        var tabPhotos = GetPhotosForReviewTab(_selectedViewedPhotoSourceReviewTabId).ToList();
        if (tabPhotos.Count == 0)
        {
            ClosePhotoViewer();
            return;
        }

        var currentPhotoForNavigation = GetPhotoViewerNavigationAnchor(_selectedViewedPhoto);
        var currentIndex = tabPhotos.FindIndex(photo => ReferenceEquals(photo, currentPhotoForNavigation));
        if (currentIndex < 0)
        {
            currentIndex = 0;
        }

        var nextIndex = (currentIndex + offset) % tabPhotos.Count;
        if (nextIndex < 0)
        {
            nextIndex += tabPhotos.Count;
        }

        await OpenPhotoViewerAsync(tabPhotos[nextIndex]);
    }

    private async Task AdvanceFullImageViewerAfterCategoryChangeAsync(string sourceCategory, int changedPhotoIndex)
    {
        var sourcePhotos = GetPhotosForCategory(sourceCategory).ToList();
        if (sourcePhotos.Count == 0)
        {
            ClosePhotoViewer();
            return;
        }

        var nextIndex = changedPhotoIndex >= 0 && changedPhotoIndex < sourcePhotos.Count
            ? changedPhotoIndex
            : 0;

        await OpenPhotoViewerAsync(sourcePhotos[nextIndex]);
    }

    private async Task AdvanceFullImageViewerAfterReviewTabItemResolvedAsync(string sourceReviewTabId, int changedPhotoIndex)
    {
        var sourcePhotos = GetPhotosForReviewTab(sourceReviewTabId).ToList();
        if (sourcePhotos.Count == 0)
        {
            ClosePhotoViewer();
            return;
        }

        var nextIndex = changedPhotoIndex >= 0 && changedPhotoIndex < sourcePhotos.Count
            ? changedPhotoIndex
            : 0;

        await OpenPhotoViewerAsync(sourcePhotos[nextIndex]);
    }

    private async Task OpenNextPhotoAfterDuplicateRemovalAsync(
        string sourceGroupId,
        IReadOnlyList<AlbumPhotoViewModel> sourceMembers,
        int sourceMemberIndex,
        string sourceReviewTabId,
        int sourceTabIndex)
    {
        if (_duplicateGroupsById.TryGetValue(sourceGroupId, out var remainingMembers))
        {
            var orderedCandidates = sourceMembers
                .Skip(Math.Max(0, sourceMemberIndex + 1))
                .Concat(sourceMembers.Take(Math.Max(0, sourceMemberIndex)))
                .Where(candidate => remainingMembers.Contains(candidate))
                .ToList();
            var nextGroupPhoto = orderedCandidates.FirstOrDefault() ?? remainingMembers.FirstOrDefault();
            if (nextGroupPhoto is not null)
            {
                await OpenPhotoViewerAsync(nextGroupPhoto);
                return;
            }
        }

        var sourcePhotos = GetPhotosForReviewTab(sourceReviewTabId).ToList();
        if (sourcePhotos.Count == 0)
        {
            ClosePhotoViewer();
            return;
        }

        var nextIndex = sourceTabIndex >= 0 && sourceTabIndex < sourcePhotos.Count
            ? sourceTabIndex
            : 0;
        await OpenPhotoViewerAsync(sourcePhotos[nextIndex]);
    }

    private IEnumerable<AlbumPhotoViewModel> GetPhotosForCategory(string category)
    {
        var photos = GetVisiblePhotos();
        var categoryPhotos = string.IsNullOrWhiteSpace(category)
            ? photos.Where(photo => string.IsNullOrWhiteSpace(photo.Category))
            : photos.Where(photo => string.Equals(photo.Category, category, StringComparison.Ordinal));
        return OrderPhotosForCurrentWorkflow(categoryPhotos);
    }

    private IEnumerable<AlbumPhotoViewModel> GetPhotosForReviewTab(string tabId)
    {
        return tabId switch
        {
            NiceReviewTabId => GetPhotosForCategory("nice"),
            OkReviewTabId => GetPhotosForCategory("ok"),
            TrashReviewTabId => GetPhotosForCategory("trash"),
            UnresolvedDuplicatesReviewTabId => GetUnresolvedDuplicatePhotos(),
            _ => GetPhotosForCategory("")
        };
    }

    private AlbumPhotoViewModel GetPhotoViewerNavigationAnchor(AlbumPhotoViewModel photo)
    {
        return !string.IsNullOrWhiteSpace(photo.DuplicateGroupId) &&
            _duplicateGroupsById.TryGetValue(photo.DuplicateGroupId, out var members)
                ? members.FirstOrDefault(member => member.IsDuplicateGroupMain) ?? photo
                : photo;
    }

    private void AddRecentPhoto(AlbumPhotoViewModel photo)
    {
        var recentPhoto = GetRecentPhotoAnchor(photo);
        var duplicateGroupId = recentPhoto.DuplicateGroupId;
        var key = string.IsNullOrWhiteSpace(duplicateGroupId)
            ? recentPhoto.PhotoId
            : $"group:{duplicateGroupId}";

        var existing = RecentPhotos.FirstOrDefault(item => string.Equals(item.Key, key, StringComparison.Ordinal));
        if (existing is not null)
        {
            RecentPhotos.Remove(existing);
        }

        RecentPhotos.Insert(0, new RecentPhotoViewModel(
            key,
            recentPhoto.PhotoId,
            duplicateGroupId,
            recentPhoto.FileName,
            recentPhoto,
            OpenRecentPhotoAsync));

        while (RecentPhotos.Count > RecentPhotoCapacity)
        {
            RecentPhotos.RemoveAt(RecentPhotos.Count - 1);
        }

        NotifyRecentPhotosChanged();
    }

    private async Task AddRecentPhotoAfterCurrentUiTurnAsync(AlbumPhotoViewModel photo)
    {
        await Task.Yield();
        if (IsPhotoViewerVisible && ReferenceEquals(_selectedViewedPhoto, photo))
        {
            AddRecentPhoto(photo);
        }
    }

    private AlbumPhotoViewModel GetRecentPhotoAnchor(AlbumPhotoViewModel photo)
    {
        if (!string.IsNullOrWhiteSpace(photo.DuplicateGroupId) &&
            _duplicateGroupsById.TryGetValue(photo.DuplicateGroupId, out var members))
        {
            return members.FirstOrDefault(member => member.IsBestInDuplicateGroup) ??
                members.FirstOrDefault() ??
                photo;
        }

        return photo;
    }

    private AlbumPhotoViewModel? ResolveRecentPhoto(RecentPhotoViewModel recentPhoto)
    {
        if (!string.IsNullOrWhiteSpace(recentPhoto.DuplicateGroupId) &&
            _duplicateGroupsById.TryGetValue(recentPhoto.DuplicateGroupId, out var members))
        {
            return members.FirstOrDefault(member => member.IsBestInDuplicateGroup) ??
                members.FirstOrDefault();
        }

        return Photos.FirstOrDefault(photo => string.Equals(photo.PhotoId, recentPhoto.PhotoId, StringComparison.Ordinal));
    }

    private async Task SetBookmarkAsync(AlbumPhotoViewModel photo)
    {
        if (_feedbackSession is null || _feedbackDatabase is null)
        {
            return;
        }

        await _reviewerFeedbackService.SaveLocalBookmarkAsync(
            _feedbackSession,
            _feedbackDatabase,
            photo.PhotoId,
            CancellationToken.None);
        NotifyBookmarkStateChanged();
        _ = SyncFeedbackAsync();
        Status = $"{photo.FileName} bookmarked.";
    }

    private AlbumPhotoViewModel? ResolveBookmarkedPhoto()
    {
        var photoId = _feedbackDatabase?.BookmarkPhotoId;
        return string.IsNullOrWhiteSpace(photoId)
            ? null
            : Photos.FirstOrDefault(photo => string.Equals(photo.PhotoId, photoId, StringComparison.Ordinal));
    }

    private void NotifyBookmarkStateChanged()
    {
        OnPropertyChanged(nameof(HasBookmarkedPhoto));
        OnPropertyChanged(nameof(CanOpenBookmarkedPhoto));
        OnPropertyChanged(nameof(CanSetCurrentPhotoBookmark));
        OnPropertyChanged(nameof(CanSetSelectedPhotoBookmark));
        OnPropertyChanged(nameof(BookmarkedPhotoName));
        SetCurrentPhotoBookmarkCommand.NotifyCanExecuteChanged();
        SetSelectedPhotoBookmarkCommand.NotifyCanExecuteChanged();
        OpenBookmarkedPhotoCommand.NotifyCanExecuteChanged();
    }

    private void RemoveRecentPhoto(RecentPhotoViewModel recentPhoto)
    {
        RecentPhotos.Remove(recentPhoto);
        NotifyRecentPhotosChanged();
    }

    private void ClearRecentPhotos()
    {
        if (RecentPhotos.Count == 0)
        {
            return;
        }

        RecentPhotos.Clear();
        NotifyRecentPhotosChanged();
    }

    private void NotifyRecentPhotosChanged()
    {
        OnPropertyChanged(nameof(HasRecentPhotos));
        OnPropertyChanged(nameof(CanOpenPreviousRecentPhoto));
        OnPropertyChanged(nameof(PhotoViewerRecentPhotos));
        OnPropertyChanged(nameof(PreviousRecentPhoto));
        OnPropertyChanged(nameof(PreviousRecentPhotoButtonTip));
        OnPropertyChanged(nameof(CanMarkCurrentPhotoSameAsPrevious));
        OpenPreviousRecentPhotoCommand.NotifyCanExecuteChanged();
        MarkCurrentPhotoSameAsPreviousCommand.NotifyCanExecuteChanged();
        _ = LoadPreviousRecentPhotoIconImageAsync();
    }

    private IEnumerable<AlbumPhotoViewModel> GetSelectedPhotos()
    {
        return Photos.Where(photo => photo.IsSelectedForBulk);
    }

    private IEnumerable<AlbumPhotoViewModel> GetVisiblePhotos()
    {
        return Photos.Where(photo => string.IsNullOrWhiteSpace(photo.DuplicateGroupId) || photo.IsDuplicateGroupMain);
    }

    private IEnumerable<AlbumPhotoViewModel> GetUnresolvedDuplicatePhotos()
    {
        return OrderPhotosForCurrentWorkflow(GetVisiblePhotos().Where(photo =>
            photo.HasDuplicateGroup &&
            !string.Equals(photo.Category, TrashReviewTabId, StringComparison.Ordinal) &&
            _duplicateGroupsById.TryGetValue(photo.DuplicateGroupId, out var members) &&
            !members.Any(member => member.IsBestInDuplicateGroup)));
    }

    private IEnumerable<AlbumPhotoViewModel> OrderPhotosForCurrentWorkflow(IEnumerable<AlbumPhotoViewModel> photos)
    {
        return _isFeedbackFinalized
            ? photos
                .OrderByDescending(photo => photo.Score)
                .ThenBy(photo => photo.FileName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(photo => photo.PhotoId, StringComparer.Ordinal)
            : photos;
    }

    private IEnumerable<AlbumPhotoViewModel> GetDuplicateGroupMembers(AlbumPhotoViewModel photo)
    {
        return !string.IsNullOrWhiteSpace(photo.DuplicateGroupId) &&
            _duplicateGroupsById.TryGetValue(photo.DuplicateGroupId, out var members)
                ? members
                : [photo];
    }

    private static string GetHighestPriorityCategory(IEnumerable<string> categories)
    {
        var categoryList = categories.ToList();
        if (categoryList.Any(category => string.Equals(category, "nice", StringComparison.Ordinal)))
        {
            return "nice";
        }

        if (categoryList.Any(category => string.Equals(category, "ok", StringComparison.Ordinal)))
        {
            return "ok";
        }

        if (categoryList.Any(category => string.Equals(category, "trash", StringComparison.Ordinal)))
        {
            return "trash";
        }

        return "";
    }

    private static string GetCategoryDisplayName(string category)
    {
        if (string.IsNullOrWhiteSpace(category))
        {
            return "Todo";
        }

        return string.Equals(category, "ok", StringComparison.Ordinal)
            ? "okay"
            : category;
    }

    private void ClearBulkPhotoSelection()
    {
        foreach (var photo in GetSelectedPhotos().ToList())
        {
            photo.IsSelectedForBulk = false;
        }

        _isBulkPhotoActionPanelPinned = false;
        _isBulkPhotoActionPanelCollapsed = false;
        UpdateBulkPhotoSelectionState();
    }

    private IReadOnlyList<string> CaptureSelectionIds()
    {
        return GetSelectedPhotos()
            .Select(photo => photo.PhotoId)
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    private void ApplySelectionIds(IReadOnlyCollection<string> selectedPhotoIds)
    {
        foreach (var photo in Photos)
        {
            photo.IsSelectedForBulk = selectedPhotoIds.Contains(photo.PhotoId, StringComparer.Ordinal);
        }

        UpdateBulkPhotoSelectionState();
    }

    private void RecordSelectionChange(IReadOnlyList<string> before, IReadOnlyList<string> after)
    {
        if (before.SequenceEqual(after, StringComparer.Ordinal))
        {
            return;
        }

        _selectionUndoHistory.Add(new SelectionHistoryEntry(before, after));
        if (_selectionUndoHistory.Count > SelectionHistoryCapacity)
        {
            _selectionUndoHistory.RemoveAt(0);
        }

        _selectionRedoHistory.Clear();
        NotifySelectionHistoryStateChanged();
    }

    private void ClearSelectionHistory()
    {
        _selectionUndoHistory.Clear();
        _selectionRedoHistory.Clear();
        NotifySelectionHistoryStateChanged();
    }

    private void NotifySelectionHistoryStateChanged()
    {
        OnPropertyChanged(nameof(CanUndoSelection));
        OnPropertyChanged(nameof(CanRedoSelection));
        OnPropertyChanged(nameof(CanClearSelection));
        UndoSelectionCommand.NotifyCanExecuteChanged();
        RedoSelectionCommand.NotifyCanExecuteChanged();
        ClearSelectedPhotosCommand.NotifyCanExecuteChanged();
    }

    private static bool UsesGoogleDriveBackend(AlbumManifest manifest)
    {
        return manifest.GoogleDrive is not null &&
            (string.Equals(manifest.DatabaseBackendType, "google-drive-folder", StringComparison.OrdinalIgnoreCase) ||
               manifest.Photos.Any(photo => string.Equals(photo.BackendType, "google-drive-file", StringComparison.OrdinalIgnoreCase)));
    }

    private static bool UsesLocalFileSystemBackend(AlbumManifest manifest)
    {
        return manifest.LocalFileSystem is not null &&
            string.Equals(manifest.DatabaseBackendType, "local-file-system", StringComparison.OrdinalIgnoreCase);
    }

    private static bool UsesReviewerFeedbackBackend(AlbumManifest manifest)
    {
        return UsesGoogleDriveBackend(manifest) || UsesLocalFileSystemBackend(manifest);
    }

    private bool IsCurrentReviewerAuthor(AlbumManifest manifest)
    {
        var reviewer = _currentReviewerIdentity ?? CreateReviewerIdentity(manifest);
        if (reviewer?.UserId is not { Length: > 0 } reviewerUserId)
        {
            return false;
        }

        return string.Equals(manifest.Author.BackendType, reviewer.BackendType, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(manifest.Author.UserId, reviewerUserId, StringComparison.Ordinal);
    }

    private async Task<IReviewerFeedbackBackend> CreateFeedbackBackendAsync(CancellationToken cancellationToken)
    {
        if (_currentManifest is null)
        {
            throw new InvalidOperationException("No album is open.");
        }

        return await CreateFeedbackBackendAsync(_currentManifest, cancellationToken);
    }

    private async Task<IReviewerFeedbackBackend> CreateFeedbackBackendAsync(
        AlbumManifest manifest,
        CancellationToken cancellationToken)
    {
        if (UsesGoogleDriveBackend(manifest))
        {
            if (manifest.GoogleDrive is null)
            {
                throw new InvalidOperationException("The Google Drive album details are missing.");
            }

            var accessToken = await GetGoogleAccessTokenAsync(cancellationToken);
            return new GoogleDriveReviewerFeedbackBackend(manifest.GoogleDrive.FeedbackFolderId, accessToken);
        }

        if (UsesLocalFileSystemBackend(manifest))
        {
            if (manifest.LocalFileSystem is null)
            {
                throw new InvalidOperationException("The local album details are missing.");
            }

            return new LocalFileSystemReviewerFeedbackBackend(manifest.LocalFileSystem.FeedbackFolderPath);
        }

        throw new InvalidOperationException("The album feedback backend is not supported.");
    }

    private static int NormalizeRotationDegrees(int rotationDegrees)
    {
        var normalized = rotationDegrees % 360;
        return normalized < 0 ? normalized + 360 : normalized;
    }

    private FeedbackReviewerIdentity? CreateReviewerIdentity(AlbumManifest manifest)
    {
        if (UsesGoogleDriveBackend(manifest))
        {
            return _googleTokenSet is null ? null : CreateGoogleReviewerIdentity(_googleTokenSet);
        }

        if (UsesLocalFileSystemBackend(manifest))
        {
            return CreateLocalReviewerIdentity();
        }

        return null;
    }

    private static FeedbackReviewerIdentity CreateGoogleReviewerIdentity(GoogleOAuthTokenSet token)
    {
        return new FeedbackReviewerIdentity
        {
            BackendType = "google",
            UserId = token.UserId ?? throw new InvalidOperationException("Google user id is missing."),
            DisplayName = token.DisplayName,
            Email = token.Email
        };
    }

    private GoogleDriveAlbumShareSettings CreateGoogleAlbumShareSettings()
    {
        if (IsGoogleAlbumPublic)
        {
            return GoogleDriveAlbumShareSettings.Public;
        }

        return new GoogleDriveAlbumShareSettings
        {
            IsPublic = false,
            UserEmailAddresses = SharedGoogleAccounts
                .Select(account => account.EmailAddress)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList()
        };
    }

    private void AddSharedGoogleAccount(string emailAddress)
    {
        if (!TryNormalizeEmailAddress(emailAddress, out var normalizedEmail))
        {
            Status = "Enter a valid Google account email address.";
            return;
        }

        if (SharedGoogleAccounts.Any(account => string.Equals(account.EmailAddress, normalizedEmail, StringComparison.OrdinalIgnoreCase)))
        {
            Status = $"{normalizedEmail} is already in the album access list.";
            return;
        }

        SharedGoogleAccounts.Add(new SharedGoogleAccountViewModel(normalizedEmail));
        Status = $"Added {normalizedEmail} to the album access list.";
    }

    private static bool TryNormalizeEmailAddress(string value, out string emailAddress)
    {
        emailAddress = "";
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        try
        {
            var trimmed = value.Trim();
            var address = new MailAddress(trimmed);
            if (!string.Equals(address.Address, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            emailAddress = address.Address;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private FeedbackReviewerIdentity? CreateLocalReviewerIdentity()
    {
        var name = AnonymousReviewerName.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        SaveLocalUserSettings();
        return new FeedbackReviewerIdentity
        {
            BackendType = "local",
            UserId = SanitizeLocalReviewerId(name),
            DisplayName = name,
            Email = null
        };
    }

    private void SaveLocalUserSettings()
    {
        _localUserSettingsStore.Save(new LocalUserSettings
        {
            AnonymousReviewerName = AnonymousReviewerName.Trim(),
            DiagnosticLogLevel = DiagnosticLogLevel,
            MaximumParallelism = GetMaximumParallelism(),
            NumberOfPicturesPerRow = NormalizeNumberOfPicturesPerRow(NumberOfPicturesPerRow),
            FixedHeader = FixedHeader,
            FixedTabs = FixedTabs,
            FixedActionPanel = FixedActionPanel,
            ShowPhotoViewerPreviousNextButtons = ShowPhotoViewerPreviousNextButtons,
            CategoryButtons = CategoryButtons,
            RotationButtons = RotationButtons,
            StretchThumbnailToFit = StretchThumbnailToFit,
            SwipeLeftAction = SelectedSwipeLeftAction.Id,
            SwipeRightAction = SelectedSwipeRightAction.Id,
            SwipeTopAction = SelectedSwipeTopAction.Id,
            SwipeBottomAction = SelectedSwipeBottomAction.Id,
            PreloadImagesWhileScrolling = PreloadImagesWhileScrolling,
            AiDuplicateResolutionBatchSize = _aiDuplicateResolutionBatchSizePreference,
            AiDuplicateResolutionDisabledCriteria = AiDuplicateResolutionCriteria.Where(item => !item.IsSelected).Select(item => item.Id).ToList(),
            AiDuplicateResolutionCustomCriteria = GetCustomAiResolutionCriteria().ToList(),
            ZoomPower = NormalizeZoomPower(ZoomPower),
            PhotoViewerAspectRatioMode = NormalizePhotoViewerAspectRatioMode(PhotoViewerAspectRatioMode),
            AlbumFastThumbnailMemoryCacheSizeMb = GetCacheSizeMb(AlbumFastThumbnailMemoryCacheSizeMb, 256),
            AlbumDetailedThumbnailMemoryCacheSizeMb = GetCacheSizeMb(AlbumDetailedThumbnailMemoryCacheSizeMb, 512),
            AlbumOriginalImageMemoryCacheSizeMb = GetCacheSizeMb(AlbumOriginalImageMemoryCacheSizeMb, 256),
            AlbumFastThumbnailBitmapCacheSizeMb = GetCacheSizeMb(AlbumFastThumbnailBitmapCacheSizeMb, 64),
            AlbumDetailedThumbnailBitmapCacheSizeMb = GetCacheSizeMb(AlbumDetailedThumbnailBitmapCacheSizeMb, 128),
            AlbumOriginalImageBitmapCacheSizeMb = GetCacheSizeMb(AlbumOriginalImageBitmapCacheSizeMb, 64),
            AlbumFastThumbnailDiskCacheSizeMb = GetCacheSizeMb(AlbumFastThumbnailDiskCacheSizeMb, 512),
            AlbumDetailedThumbnailDiskCacheSizeMb = GetCacheSizeMb(AlbumDetailedThumbnailDiskCacheSizeMb, 2048),
            AlbumOriginalImageDiskCacheSizeMb = GetCacheSizeMb(AlbumOriginalImageDiskCacheSizeMb, 2048),
            PictureDefaultDownloadDirectoryPath = PictureDefaultDownloadDirectoryPath.Trim(),
            UncategorizedDefaultDownloadDirectoryPath = UncategorizedDefaultDownloadDirectoryPath.Trim(),
            NiceDefaultDownloadDirectoryPath = NiceDefaultDownloadDirectoryPath.Trim(),
            OkDefaultDownloadDirectoryPath = OkDefaultDownloadDirectoryPath.Trim(),
            TrashDefaultDownloadDirectoryPath = TrashDefaultDownloadDirectoryPath.Trim()
        });
        ApplyImageCacheSettings();
    }

    private void ApplyImageCacheSettings()
    {
        var previousLimits = _imageCache.Limits;
        var limits = new AlbumImageCacheLimits(
            AlbumImageCacheLimits.Megabytes(GetCacheSizeMb(AlbumFastThumbnailMemoryCacheSizeMb, 256)),
            AlbumImageCacheLimits.Megabytes(GetCacheSizeMb(AlbumDetailedThumbnailMemoryCacheSizeMb, 512)),
            AlbumImageCacheLimits.Megabytes(GetCacheSizeMb(AlbumOriginalImageMemoryCacheSizeMb, 256)),
            AlbumImageCacheLimits.Megabytes(GetCacheSizeMb(AlbumFastThumbnailBitmapCacheSizeMb, 64)),
            AlbumImageCacheLimits.Megabytes(GetCacheSizeMb(AlbumDetailedThumbnailBitmapCacheSizeMb, 128)),
            AlbumImageCacheLimits.Megabytes(GetCacheSizeMb(AlbumOriginalImageBitmapCacheSizeMb, 64)),
            AlbumImageCacheLimits.Megabytes(GetCacheSizeMb(AlbumFastThumbnailDiskCacheSizeMb, 512)),
            AlbumImageCacheLimits.Megabytes(GetCacheSizeMb(AlbumDetailedThumbnailDiskCacheSizeMb, 2048)),
            AlbumImageCacheLimits.Megabytes(GetCacheSizeMb(AlbumOriginalImageDiskCacheSizeMb, 2048)));
        var cacheSettingsChanged = previousLimits != limits;

        _imageCache.Limits = limits;
        if (cacheSettingsChanged)
        {
            _albumImageListLoader.RestartPreservingState(GetMaximumParallelism());
        }
        else
        {
            _albumImageListLoader.UpdateSettings(GetMaximumParallelism());
        }
    }

    private void PersistLocalUserSettingsIfReady()
    {
        if (_isLoadingLocalUserSettings)
        {
            return;
        }

        SaveLocalUserSettings();
    }

    private void SaveAlbumOpenHistory()
    {
        _albumOpenHistoryStore.Save(new AlbumOpenHistory
        {
            LastOpenAlbumLink = _lastOpenAlbumLink.Trim(),
            RecentAlbums = RecentAlbums.Select(album => new RecentAlbumSettings
            {
                Title = album.Title,
                Link = album.Link,
                Location = album.Location,
                OpenedAt = album.OpenedAt
            }).ToList()
        });
    }

    private static string SanitizeLocalReviewerId(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sanitized = new string(value.Select(character => invalid.Contains(character) ? '_' : character).ToArray());
        return string.IsNullOrWhiteSpace(sanitized) ? "anonymous" : sanitized;
    }

    private int GetMaximumParallelism()
    {
        MaximumParallelism = NormalizeMaximumParallelism(MaximumParallelism);
        return MaximumParallelism;
    }

    private static int NormalizeMaximumParallelism(int value)
    {
        return Math.Clamp(value <= 0 ? LocalUserSettings.DefaultMaximumParallelism : value, 1, 64);
    }

    private static int NormalizeNumberOfPicturesPerRow(int value)
    {
        return Math.Clamp(value <= 0 ? LocalUserSettings.DefaultPicturesPerRow : value, 1, 8);
    }

    private static int NormalizeZoomPower(int value)
    {
        return Math.Clamp(value <= 0 ? LocalUserSettings.DefaultZoomPower : value, 2, 10000);
    }

    private static string NormalizePhotoViewerAspectRatioMode(string? value)
    {
        return string.Equals(value, "stretch-to-fit", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(value, "full-wide", StringComparison.OrdinalIgnoreCase)
            ? "stretch-to-fit"
            : LocalUserSettings.DefaultPhotoViewerAspectRatioMode;
    }

    private static int NormalizeCacheSizeMb(int value, int defaultValue)
    {
        return Math.Clamp(value < 0 ? defaultValue : value, 0, 1024 * 64);
    }

    private static int GetCacheSizeMb(int value, int defaultValue)
    {
        return NormalizeCacheSizeMb(value, defaultValue);
    }

    private static bool IsSupportedAlbumLink(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        return AlbumLinkParser.TryGetLocalManifestPath(value) is not null ||
            AlbumLinkParser.TryGetManifestFileId(value) is not null;
    }

    partial void OnOpenAlbumLinkChanged(string value)
    {
        OnPropertyChanged(nameof(CanOpenAlbumLink));
        OpenAlbumFromSidebarCommand.NotifyCanExecuteChanged();
    }

    partial void OnSelectedAlbumTypeChanged(AlbumTypeOptionViewModel? value)
    {
        OnPropertyChanged(nameof(IsAlbumSettingsVisible));
        OnPropertyChanged(nameof(IsGoogleDriveAlbumSettingsVisible));
        OnPropertyChanged(nameof(IsLocalAlbumSettingsVisible));
        OnPropertyChanged(nameof(IsGoogleAlbumRestrictedSharingVisible));
    }

    partial void OnMainTabIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsCreateViewVisible));
        OnPropertyChanged(nameof(IsOpenViewVisible));
        OnPropertyChanged(nameof(IsSettingsViewVisible));
        OnPropertyChanged(nameof(IsOpenAlbumHeaderActionsVisible));
        OnPropertyChanged(nameof(IsOpenAlbumWorkflowStatusVisible));
        OnPropertyChanged(nameof(IsImageListFooterVisible));
    }

    partial void OnCurrentSidebarAlbumChanged(RecentAlbumViewModel? value)
    {
        OnPropertyChanged(nameof(HasCurrentSidebarAlbum));
        UpdateSidebarRecentAlbums();
    }

    partial void OnIsGoogleAlbumPublicChanged(bool value)
    {
        OnPropertyChanged(nameof(IsGoogleAlbumRestricted));
        OnPropertyChanged(nameof(IsGoogleAlbumRestrictedSharingVisible));
    }

    partial void OnAnonymousReviewerNameChanged(string value)
    {
        PersistLocalUserSettingsIfReady();
    }

    partial void OnMaximumParallelismChanged(int value)
    {
        PersistLocalUserSettingsIfReady();
    }

    partial void OnNumberOfPicturesPerRowChanged(int value)
    {
        NumberOfPicturesPerRow = NormalizeNumberOfPicturesPerRow(value);
        RebuildCategoryRows();
        UpdateAlbumPhotoCardSize(_lastAlbumPhotoListWidth);
        PersistLocalUserSettingsIfReady();
    }

    partial void OnFixedHeaderChanged(bool value)
    {
        PersistLocalUserSettingsIfReady();
    }

    partial void OnFixedTabsChanged(bool value)
    {
        PersistLocalUserSettingsIfReady();
    }

    partial void OnFixedActionPanelChanged(bool value)
    {
        PersistLocalUserSettingsIfReady();
    }

    partial void OnShowPhotoViewerPreviousNextButtonsChanged(bool value)
    {
        PersistLocalUserSettingsIfReady();
    }

    partial void OnCategoryButtonsChanged(bool value)
    {
        PersistLocalUserSettingsIfReady();
    }

    partial void OnRotationButtonsChanged(bool value)
    {
        PersistLocalUserSettingsIfReady();
    }

    partial void OnStretchThumbnailToFitChanged(bool value) => PersistLocalUserSettingsIfReady();

    partial void OnPreloadImagesWhileScrollingChanged(bool value)
    {
        if (value) _albumImageListLoader.SetListLoadingPaused(false);
        PersistLocalUserSettingsIfReady();
    }

    partial void OnZoomPowerChanged(int value)
    {
        ZoomPower = NormalizeZoomPower(value);
        PersistLocalUserSettingsIfReady();
    }

    partial void OnPhotoViewerAspectRatioModeChanged(string value)
    {
        var normalized = NormalizePhotoViewerAspectRatioMode(value);
        if (!string.Equals(value, normalized, StringComparison.Ordinal))
        {
            PhotoViewerAspectRatioMode = normalized;
            return;
        }

        OnPropertyChanged(nameof(IsPhotoViewerOriginalAspectRatioMode));
        OnPropertyChanged(nameof(IsPhotoViewerStretchToFitAspectRatioMode));
        if (_imageCache is { } cache)
        {
            var viewport = cache.PhotoViewerViewport;
            if (viewport.Width > 0) SetPhotoViewerViewportSize(viewport.Width, viewport.Height);
        }
        PersistLocalUserSettingsIfReady();
    }

    partial void OnAlbumFastThumbnailMemoryCacheSizeMbChanged(int value)
    {
        PersistLocalUserSettingsIfReady();
    }

    partial void OnAlbumDetailedThumbnailMemoryCacheSizeMbChanged(int value)
    {
        PersistLocalUserSettingsIfReady();
    }

    partial void OnAlbumOriginalImageMemoryCacheSizeMbChanged(int value)
    {
        PersistLocalUserSettingsIfReady();
    }

    partial void OnAlbumFastThumbnailBitmapCacheSizeMbChanged(int value)
    {
        PersistLocalUserSettingsIfReady();
    }

    partial void OnAlbumDetailedThumbnailBitmapCacheSizeMbChanged(int value)
    {
        PersistLocalUserSettingsIfReady();
    }

    partial void OnAlbumOriginalImageBitmapCacheSizeMbChanged(int value)
    {
        PersistLocalUserSettingsIfReady();
    }

    partial void OnAlbumFastThumbnailDiskCacheSizeMbChanged(int value)
    {
        PersistLocalUserSettingsIfReady();
    }

    partial void OnAlbumDetailedThumbnailDiskCacheSizeMbChanged(int value)
    {
        PersistLocalUserSettingsIfReady();
    }

    partial void OnAlbumOriginalImageDiskCacheSizeMbChanged(int value)
    {
        PersistLocalUserSettingsIfReady();
    }

    partial void OnPictureDefaultDownloadDirectoryPathChanged(string value)
    {
        PersistLocalUserSettingsIfReady();
    }

    partial void OnUncategorizedDefaultDownloadDirectoryPathChanged(string value)
    {
        PersistLocalUserSettingsIfReady();
    }

    partial void OnNiceDefaultDownloadDirectoryPathChanged(string value)
    {
        PersistLocalUserSettingsIfReady();
    }

    partial void OnOkDefaultDownloadDirectoryPathChanged(string value)
    {
        PersistLocalUserSettingsIfReady();
    }

    partial void OnTrashDefaultDownloadDirectoryPathChanged(string value)
    {
        PersistLocalUserSettingsIfReady();
    }

    partial void OnIsAuthorFlowVisibleChanged(bool value)
    {
        OnPropertyChanged(nameof(IsFlowReviewTabVisible));
        OnPropertyChanged(nameof(IsFlowReviewTabSelected));
        if (value && _isFlowTabActive)
        {
            StartFlowMonitor();
        }
        else
        {
            StopFlowMonitor();
        }
    }

    partial void OnIsFeedbackCommittedChanged(bool value)
    {
        UpdateFeedbackControlState();
        UpdateCurrentPhotoActionVisibility();
    }

    partial void OnIsFeedbackPassedChanged(bool value)
    {
        UpdateFeedbackControlState();
        UpdateCurrentPhotoActionVisibility();
    }

    partial void OnShareLinkChanged(string value)
    {
        OnPropertyChanged(nameof(IsCreateResultVisible));
    }

    partial void OnAlbumWorkflowStatusChanged(string value)
    {
        OnPropertyChanged(nameof(IsAlbumWorkflowStatusVisible));
        OnPropertyChanged(nameof(IsOpenAlbumWorkflowStatusVisible));
    }

    partial void OnAlbumDownloadProgressWarningChanged(string value)
    {
        OnPropertyChanged(nameof(IsAlbumDownloadProgressWarningVisible));
    }

    partial void OnIsAlbumDownloadProgressVisibleChanged(bool value)
    {
        OnPropertyChanged(nameof(IsAlbumProgressDialogsVisible));
    }

    partial void OnAlbumDownloadProgressMessageChanged(string value)
    {
        UpdateLongRunningOperation(
            _albumDownloadLongRunningOperationId,
            LongRunningOperationKind.Download,
            "Picshare download",
            value,
            AlbumDownloadProgressValue,
            AlbumDownloadProgressMaximum);
    }

    partial void OnAlbumDownloadProgressValueChanged(int value)
    {
        UpdateLongRunningOperation(
            _albumDownloadLongRunningOperationId,
            LongRunningOperationKind.Download,
            "Picshare download",
            AlbumDownloadProgressMessage,
            value,
            AlbumDownloadProgressMaximum);
    }

    partial void OnAlbumDownloadProgressMaximumChanged(int value)
    {
        UpdateLongRunningOperation(
            _albumDownloadLongRunningOperationId,
            LongRunningOperationKind.Download,
            "Picshare download",
            AlbumDownloadProgressMessage,
            AlbumDownloadProgressValue,
            value);
    }

    partial void OnAlbumCreationProgressWarningChanged(string value)
    {
        OnPropertyChanged(nameof(IsAlbumCreationProgressWarningVisible));
    }

    partial void OnIsAlbumCreationProgressVisibleChanged(bool value)
    {
        OnPropertyChanged(nameof(IsAlbumProgressDialogsVisible));
    }

    partial void OnAlbumCreationProgressMessageChanged(string value)
    {
        UpdateLongRunningOperation(
            _albumCreationLongRunningOperationId,
            LongRunningOperationKind.AlbumCreation,
            "Creating Picshare album",
            value,
            AlbumCreationProgressValue,
            AlbumCreationProgressMaximum);
    }

    partial void OnAlbumCreationProgressValueChanged(int value)
    {
        UpdateLongRunningOperation(
            _albumCreationLongRunningOperationId,
            LongRunningOperationKind.AlbumCreation,
            "Creating Picshare album",
            AlbumCreationProgressMessage,
            value,
            AlbumCreationProgressMaximum);
    }

    partial void OnAlbumCreationProgressMaximumChanged(int value)
    {
        UpdateLongRunningOperation(
            _albumCreationLongRunningOperationId,
            LongRunningOperationKind.AlbumCreation,
            "Creating Picshare album",
            AlbumCreationProgressMessage,
            AlbumCreationProgressValue,
            value);
    }

    partial void OnAlbumDeletionProgressWarningChanged(string value)
    {
        OnPropertyChanged(nameof(IsAlbumDeletionProgressWarningVisible));
    }

    partial void OnAlbumDeletionProgressMessageChanged(string value)
    {
        UpdateLongRunningOperation(
            _albumDeletionLongRunningOperationId,
            LongRunningOperationKind.AlbumDeletion,
            "Deleting Picshare album",
            value,
            AlbumDeletionProgressValue,
            AlbumDeletionProgressMaximum);
    }

    partial void OnAlbumDeletionProgressValueChanged(int value)
    {
        UpdateLongRunningOperation(
            _albumDeletionLongRunningOperationId,
            LongRunningOperationKind.AlbumDeletion,
            "Deleting Picshare album",
            AlbumDeletionProgressMessage,
            value,
            AlbumDeletionProgressMaximum);
    }

    partial void OnAlbumDeletionProgressMaximumChanged(int value)
    {
        UpdateLongRunningOperation(
            _albumDeletionLongRunningOperationId,
            LongRunningOperationKind.AlbumDeletion,
            "Deleting Picshare album",
            AlbumDeletionProgressMessage,
            AlbumDeletionProgressValue,
            value);
    }

    partial void OnAlbumOpenProgressMessageChanged(string value)
    {
        UpdateLongRunningOperation(
            _albumOpenLongRunningOperationId,
            LongRunningOperationKind.AlbumOpen,
            "Opening Picshare album",
            value,
            AlbumOpenProgressValue,
            AlbumOpenProgressMaximum);
    }

    partial void OnIsAlbumOpenProgressVisibleChanged(bool value)
    {
        OnPropertyChanged(nameof(IsAlbumProgressDialogsVisible));
    }

    partial void OnAlbumOpenProgressValueChanged(int value)
    {
        UpdateLongRunningOperation(
            _albumOpenLongRunningOperationId,
            LongRunningOperationKind.AlbumOpen,
            "Opening Picshare album",
            AlbumOpenProgressMessage,
            value,
            AlbumOpenProgressMaximum);
    }

    partial void OnAlbumOpenProgressMaximumChanged(int value)
    {
        UpdateLongRunningOperation(
            _albumOpenLongRunningOperationId,
            LongRunningOperationKind.AlbumOpen,
            "Opening Picshare album",
            AlbumOpenProgressMessage,
            AlbumOpenProgressValue,
            value);
    }

    partial void OnGoogleSignInUrlChanged(string value)
    {
        OnPropertyChanged(nameof(IsGoogleSignInInstructionVisible));
    }

    partial void OnIsGoogleSignInPendingChanged(bool value)
    {
        OnPropertyChanged(nameof(IsGoogleSignInInstructionVisible));
        OnPropertyChanged(nameof(GoogleConnectionStatus));
        OnPropertyChanged(nameof(GoogleAuthorizationStatus));
    }

    partial void OnIsGoogleSignedInChanged(bool value)
    {
        OnPropertyChanged(nameof(GoogleConnectionStatus));
        OnPropertyChanged(nameof(GoogleAuthorizationStatus));
        OnPropertyChanged(nameof(IsGoogleSignedOut));
    }

    private sealed record FeedbackUndoScope(
        string Description,
        FeedbackUndoRegion RegionBefore,
        FeedbackUndoViewState BeforeView);

    private sealed record FeedbackUndoEntry(
        string Description,
        FeedbackUndoRegion RegionBefore,
        FeedbackUndoRegion RegionAfter,
        FeedbackUndoViewState BeforeView,
        FeedbackUndoViewState AfterView);

    private sealed record SelectionHistoryEntry(
        IReadOnlyList<string> BeforeSelectedPhotoIds,
        IReadOnlyList<string> AfterSelectedPhotoIds);

    private sealed record FeedbackUndoRegion(
        IReadOnlyList<string> AffectedPhotoIds,
        IReadOnlyList<FeedbackUndoCategoryValue> Categories,
        IReadOnlyList<DuplicatePhotoGroup> DuplicateGroups,
        IReadOnlyList<FeedbackUndoRotationValue> Rotations);

    private sealed record FeedbackUndoRotationValue(string PhotoId, bool HadValue, int Value);

    private sealed record FeedbackUndoCategoryValue(
        string PhotoId,
        bool HadValue,
        string Value);

    private sealed record FeedbackUndoViewState(
        bool IsPhotoViewerVisible,
        string ViewedPhotoId,
        string ActiveReviewTabId,
        IReadOnlyList<string> SelectedPhotoIds);

    private void ResetCreateInputs()
    {
        AlbumTitle = "New album";
        TargetNicePhotoCount = 0;
        ImportDate = DateTimeOffset.Now;
        ParentDriveFolderId = "";
        SelectedDriveFolderName = "Please select a folder";
        IsDriveFolderSelected = false;
        IsGoogleAlbumPublic = true;
        GoogleAlbumShareEmail = "";
        GoogleContactSearchText = "";
        GoogleContactSearchStatus = "";
        SharedGoogleAccounts.Clear();
        GoogleContactSuggestions.Clear();
        OnPropertyChanged(nameof(HasGoogleContactSuggestions));
        SelectedLocalAlbumDestinationName = "Please select a folder";
        LocalAlbumDestinationPath = "";
        IsLocalAlbumDestinationSelected = false;
        CurrentDriveFolderId = "root";
        CurrentDriveFolderName = "My Drive";
        CurrentDriveFolderCanBeUsed = true;
        NewDriveFolderName = "";
        IsCreateDriveFolderDialogVisible = false;
        DriveItems.Clear();
        _driveFolderPath.Clear();
        _driveNextPageToken = null;
        OnPropertyChanged(nameof(HasMoreDriveItems));
        SelectedAlbumPhoto = null;
        AlbumPhotos.Clear();
        RefreshAlbumPhotoRows();
        ImportCandidates.Clear();
        RefreshImportCandidateRows();
        IsFolderDateImportVisible = false;
        FolderDateImportSourceText = "";
        _folderDateImportFolders.Clear();
        OnPropertyChanged(nameof(IsImportCandidatesVisible));
    }

    private void RefreshAlbumPhotoRows()
    {
        RefreshSourceRows(AlbumPhotoRows, AlbumPhotos);
        UpdateAlbumPhotoSourceSelectionState();
    }

    private void RefreshImportCandidateRows()
    {
        RefreshSourceRows(ImportCandidateRows, ImportCandidates);
    }

    private static void RefreshSourceRows(
        ObservableCollection<AlbumPhotoSourceRowViewModel> rows,
        IEnumerable<AlbumPhotoSourceViewModel> photos)
    {
        rows.Clear();
        foreach (var row in photos.Chunk(LocalUserSettings.DefaultPicturesPerRow))
        {
            rows.Add(new AlbumPhotoSourceRowViewModel(row));
        }
    }

    private IEnumerable<AlbumPhotoSourceViewModel> GetSelectedAlbumPhotoSources()
    {
        return AlbumPhotos.Where(photo => photo.IsSelected);
    }

    private void ClearAlbumPhotoSourceSelection()
    {
        foreach (var photo in GetSelectedAlbumPhotoSources().ToList())
        {
            photo.IsSelected = false;
        }

        UpdateAlbumPhotoSourceSelectionState();
    }

    private void UpdateAlbumPhotoSourceSelectionState()
    {
        var selectedCount = AlbumPhotos.Count(photo => photo.IsSelected);
        SelectedAlbumPhotoSourceCount = selectedCount;
        IsAlbumPhotoSourceActionPanelVisible = selectedCount > 0;
        AlbumPhotoSourceSelectionStatus = selectedCount == 0
            ? ""
            : $"{selectedCount} selected";
    }

    private async Task<string> GetGoogleMediaAccessTokenAsync(CancellationToken cancellationToken)
    {
        // Image workers run in parallel. Refresh once on the UI thread, and avoid rewriting
        // the token store or raising UI notifications for every image when the token is valid.
        await _googleMediaTokenGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await Dispatcher.UIThread.InvokeAsync(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (_googleTokenSet is { } tokenSet && tokenSet.ExpiresAt > DateTimeOffset.UtcNow.AddMinutes(2))
                    return Task.FromResult(tokenSet.AccessToken);
                return GetGoogleAccessTokenAsync(cancellationToken);
            });
        }
        finally { _googleMediaTokenGate.Release(); }
    }

    private async Task<string> GetGoogleAccessTokenAsync(CancellationToken cancellationToken)
    {
        if (_googleTokenSet is null)
        {
            throw new InvalidOperationException("Google Drive is not connected.");
        }

        if (_googleTokenSet.ExpiresAt > DateTimeOffset.UtcNow.AddMinutes(2))
        {
            _googleTokenSet = await PrepareGoogleTokenAsync(_googleTokenSet, cancellationToken);
            _tokenStore.Save(_googleTokenSet);
            IsGoogleSignedIn = true;
            OnPropertyChanged(nameof(GoogleConnectionStatus));
            return _googleTokenSet.AccessToken;
        }

        if (string.IsNullOrWhiteSpace(_googleTokenSet.RefreshToken))
        {
            IsGoogleSignedIn = false;
            throw new InvalidOperationException("Google session expired. Sign in again.");
        }

        var clientId = _settingsProvider.GoogleOAuthClientId;
        if (string.IsNullOrWhiteSpace(clientId))
        {
            IsGoogleSignedIn = false;
            throw new InvalidOperationException(_settingsProvider.MissingGoogleOAuthClientIdMessage);
        }

        try
        {
            var currentToken = _googleTokenSet;
            var refreshedToken = await _oauthClient.RefreshAsync(
                clientId.Trim(),
                _settingsProvider.GoogleOAuthClientSecret,
                currentToken.RefreshToken,
                cancellationToken);
            _googleTokenSet = await PrepareGoogleTokenAsync(
                refreshedToken with
                {
                    UserId = currentToken.UserId,
                    Email = currentToken.Email,
                    DisplayName = currentToken.DisplayName
                },
                cancellationToken);
            _tokenStore.Save(_googleTokenSet);
        }
        catch
        {
            _tokenStore.Clear();
            IsGoogleSignedIn = false;
            throw;
        }

        IsGoogleSignedIn = true;
        OnPropertyChanged(nameof(GoogleConnectionStatus));
        return _googleTokenSet.AccessToken;
    }

    private async Task<GoogleOAuthTokenSet> PrepareGoogleTokenAsync(GoogleOAuthTokenSet tokenSet, CancellationToken cancellationToken)
    {
        EnsureRequiredGoogleScopes(tokenSet);

        if (!string.IsNullOrWhiteSpace(tokenSet.UserId))
        {
            return tokenSet;
        }

        var userInfo = await _googleUserInfoClient.GetUserInfoAsync(tokenSet.AccessToken, cancellationToken);
        return tokenSet with
        {
            UserId = userInfo.UserId,
            Email = userInfo.Email,
            DisplayName = userInfo.DisplayName
        };
    }

    private static void EnsureRequiredGoogleScopes(GoogleOAuthTokenSet tokenSet)
    {
        if (string.IsNullOrWhiteSpace(tokenSet.Scope))
        {
            throw new InvalidOperationException("Google authorization is missing scope information. Sign in again.");
        }

        var scopes = tokenSet.Scope.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (!scopes.Contains("https://www.googleapis.com/auth/drive", StringComparer.Ordinal))
        {
            throw new InvalidOperationException("Google Drive permission was not granted. Sign in again and allow Drive access.");
        }

        if (!scopes.Contains("openid", StringComparer.Ordinal))
        {
            throw new InvalidOperationException("Google identity permission was not granted. Sign in again and allow profile access.");
        }
    }

    private static bool HasGoogleScope(GoogleOAuthTokenSet tokenSet, string scope)
    {
        return !string.IsNullOrWhiteSpace(tokenSet.Scope) &&
            tokenSet.Scope
                .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Contains(scope, StringComparer.Ordinal);
    }
}
