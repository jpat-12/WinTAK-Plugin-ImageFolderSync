using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.ComponentModel.Composition;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using System.Xml;
using TAKEngine.Core;
using Prism.Events;
using WinTak.Common.CoT;
using WinTak.Common.Messaging;
using WinTak.Common.Services;
using WinTak.Common.Time;
using WinTak.CursorOnTarget.Services;
using WinTak.Framework.Docking;
using WinTak.Framework.Docking.Attributes;
using WinTak.Net.Contacts;
using WinTak.Net.Missions;
using ImageFolderSync.Models;
using ImageFolderSync.Services;
using ImageFolderSync.Views;

namespace ImageFolderSync.ViewModels
{
    [DockPane(ID, "Image Folder Sync", Content = typeof(ImageSyncView))]
    [Export(typeof(IDockPane))]
    public class ImageSyncDockPane : DockPane, IDisposable
    {
        internal const string ID = "ImageFolderSync_ImageSyncDockPane";

        private const string CotType = "a-u-G";

        private static readonly string AttachmentsRoot =
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "WinTAK", "attachments");

        private static readonly TimeSpan MarkerStaleness = TimeSpan.FromDays(365);

        private static readonly string SettingsPath =
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "WinTAK", "ImageFolderSync.settings");

        // One SHA-256 per line for every photo already sent over the network.
        private static readonly string SentRecordPath =
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "WinTAK", "ImageFolderSync.sent");

        // ── Send-mode display labels (index matches SendMode enum) ───────────────
        private static readonly string[] SendModeLabels =
        {
            "None (local map only)",
            "Broadcast to all",
            "Specific contacts",
            "DataSync mission"
        };

        // ── Injected services ────────────────────────────────────────────────────

        private readonly IDockingManager         _dockingManager;
        private readonly ICotMessageSender        _cotSender;
        private readonly ICommunicationService    _communicationService;
        private readonly IEventAggregator         _eventAggregator;
        private readonly IContactService          _contactService;
        private readonly IMissionCoTSender        _missionCotSender;
        private readonly IMissionsService         _missionsService;
        private readonly FolderWatcherService     _watcher =
            new FolderWatcherService(entry => PhotoMetadataReader.TryRead(entry));
        private readonly SentImageStore           _sentImages = new SentImageStore(SentRecordPath);

        // ── Observable state ─────────────────────────────────────────────────────

        private string _watchedFolder;
        public string WatchedFolder
        {
            get => _watchedFolder;
            private set { _watchedFolder = value; RaisePropertyChanged(nameof(WatchedFolder)); }
        }

        private bool _includeSubfolders;
        /// <summary>Also watch folders inside the chosen one, e.g. a camera card's DCIM\100XXXXX.</summary>
        public bool IncludeSubfolders
        {
            get => _includeSubfolders;
            set
            {
                if (_includeSubfolders == value) return;
                _includeSubfolders = value;
                RaisePropertyChanged(nameof(IncludeSubfolders));
                if (IsWatching) StartWatching(_watchedFolder);
                else SaveSettings();
            }
        }

        // On unless the user turns it off. Nothing is sent at all while Auto-Send is None.
        private bool _sendSmallPhotos = true;
        /// <summary>After each marker, also send a small copy of the photo to the same people.</summary>
        public bool SendSmallPhotos
        {
            get => _sendSmallPhotos;
            set
            {
                if (_sendSmallPhotos == value) return;
                _sendSmallPhotos = value;
                RaisePropertyChanged(nameof(SendSmallPhotos));
                SaveSettings();
            }
        }

        private bool _isWatching;
        public bool IsWatching
        {
            get => _isWatching;
            private set
            {
                _isWatching = value;
                RaisePropertyChanged(nameof(IsWatching));
                RaisePropertyChanged(nameof(IsNotWatching));
                RaisePropertyChanged(nameof(StatusText));
            }
        }

        public bool IsNotWatching => !_isWatching;

        private string _statusText = "No folder selected.";
        public string StatusText
        {
            get => _statusText;
            private set { _statusText = value; RaisePropertyChanged(nameof(StatusText)); }
        }

        public ObservableCollection<ImageEntry> Images { get; } =
            new ObservableCollection<ImageEntry>();

        private ImageEntry _selectedImage;
        public ImageEntry SelectedImage
        {
            get => _selectedImage;
            set
            {
                _selectedImage = value;
                RaisePropertyChanged(nameof(SelectedImage));
                if (value?.IsOnMap == true)
                    _eventAggregator
                        .GetEvent<PubSubEvent<PanToMapObjectMessage>>()
                        .Publish(new PanToMapObjectMessage(value.Uid));
            }
        }

        // ── Time-window filter (list + thumbnail strip) ──────────────────────────

        public IReadOnlyList<TimeWindow> TimeWindowOptions => TimeWindow.Options;

        private int _timeWindowIndex;  // default: All photos
        public int SelectedTimeWindowIndex
        {
            get => _timeWindowIndex;
            set
            {
                if (_timeWindowIndex == value) return;
                _timeWindowIndex = value;
                RaisePropertyChanged(nameof(SelectedTimeWindowIndex));
                ApplyTimeWindow();
                SaveSettings();
            }
        }

        private int _visibleImageCount;
        /// <summary>"12 of 40 photos" when a window is active, else "40 photos".</summary>
        public string FilterSummary =>
            TimeWindow.At(_timeWindowIndex).Length == null
                ? $"{Images.Count} photos"
                : $"{_visibleImageCount} of {Images.Count} photos";

        private ICollectionView _imagesView;
        private DispatcherTimer _timeWindowTimer;

        // A sliding window ("last hour") has to be re-applied as time passes.
        private static readonly TimeSpan TimeWindowRefreshInterval = TimeSpan.FromMinutes(1);

        private void InitTimeWindowFilter()
        {
            _imagesView = CollectionViewSource.GetDefaultView(Images);
            _imagesView.Filter = o =>
                o is ImageEntry e &&
                TimeWindow.At(_timeWindowIndex).Contains(e.TakenAtUtc, DateTime.UtcNow);

            Images.CollectionChanged += (s, e) => UpdateFilterSummary();

            if (Application.Current?.Dispatcher != null)
            {
                _timeWindowTimer = new DispatcherTimer(
                    TimeWindowRefreshInterval, DispatcherPriority.Background,
                    (s, e) => { if (TimeWindow.At(_timeWindowIndex).Length != null) ApplyTimeWindow(); },
                    Application.Current.Dispatcher);
                _timeWindowTimer.Start();
            }
        }

        private void ApplyTimeWindow() => RunOnUI(() =>
        {
            _imagesView?.Refresh();
            UpdateFilterSummary();
        });

        private void UpdateFilterSummary()
        {
            _visibleImageCount = _imagesView?.Cast<object>().Count() ?? Images.Count;
            RaisePropertyChanged(nameof(FilterSummary));
        }

        // ── Auto-send state ──────────────────────────────────────────────────────

        public IReadOnlyList<string> SendModeOptions => SendModeLabels;

        // Default is local only: photos carry GPS positions, so nothing leaves this machine
        // until the user picks who should get them.
        private int _sendModeIndex = 0;
        public int SelectedSendModeIndex
        {
            get => _sendModeIndex;
            set
            {
                if (_sendModeIndex == value) return;
                _sendModeIndex = value;
                RaisePropertyChanged(nameof(SelectedSendModeIndex));
                RaisePropertyChanged(nameof(ContactsListVisibility));
                RaisePropertyChanged(nameof(MissionsPickerVisibility));
                SaveSettings();

                // Auto-populate when user switches to a mode that needs a list
                if (CurrentSendMode == SendMode.SelectedContacts && AvailableContacts.Count == 0)
                    OnRefreshContacts();
                else if (CurrentSendMode == SendMode.DataSyncMission && AvailableMissions.Count == 0)
                    OnRefreshMissions();
            }
        }

        private SendMode CurrentSendMode => (SendMode)_sendModeIndex;

        public Visibility ContactsListVisibility =>
            CurrentSendMode == SendMode.SelectedContacts ? Visibility.Visible : Visibility.Collapsed;

        public Visibility MissionsPickerVisibility =>
            CurrentSendMode == SendMode.DataSyncMission ? Visibility.Visible : Visibility.Collapsed;

        public ObservableCollection<SelectableContact> AvailableContacts { get; } =
            new ObservableCollection<SelectableContact>();

        // The picked contacts, including any not in the list right now (offline, or the list
        // has not been loaded since WinTAK started).
        private readonly HashSet<string> _selectedContactUids = new HashSet<string>(StringComparer.Ordinal);

        public ObservableCollection<SelectableMission> AvailableMissions { get; } =
            new ObservableCollection<SelectableMission>();

        private SelectableMission _selectedMission;
        public SelectableMission SelectedMission
        {
            get => _selectedMission;
            set
            {
                _selectedMission = value;
                RaisePropertyChanged(nameof(SelectedMission));
                SaveSettings();
            }
        }

        // ── Commands ─────────────────────────────────────────────────────────────

        public ICommand BrowseFolderCommand      { get; }
        public ICommand StopWatchingCommand       { get; }
        public ICommand RetryNoGpsCommand         { get; }
        public ICommand RefreshContactsCommand    { get; }
        public ICommand RefreshMissionsCommand    { get; }

        // ── Constructor ──────────────────────────────────────────────────────────

        [ImportingConstructor]
        public ImageSyncDockPane(
            IDockingManager      dockingManager,
            ICotMessageSender    cotSender,
            ICommunicationService communicationService,
            IEventAggregator     eventAggregator,
            IContactService      contactService,
            IMissionCoTSender    missionCotSender,
            IMissionsService     missionsService)
        {
            _dockingManager       = dockingManager;
            _cotSender            = cotSender;
            _communicationService = communicationService;
            _eventAggregator      = eventAggregator;
            _contactService       = contactService;
            _missionCotSender     = missionCotSender;
            _missionsService      = missionsService;

            BrowseFolderCommand   = new RelayCommand(OnBrowseFolder);
            StopWatchingCommand   = new RelayCommand(OnStopWatching,  () => IsWatching);
            RetryNoGpsCommand     = new RelayCommand(OnRetryNoGps,    () => IsWatching);
            RefreshContactsCommand = new RelayCommand(OnRefreshContacts);
            RefreshMissionsCommand = new RelayCommand(OnRefreshMissions);

            _watcher.ImageAdded   += OnImageAdded;
            _watcher.ImageRemoved += OnImageRemoved;
            _watcher.ImageRenamed += OnImageRenamed;

            var settings = LoadSettings();
            _sendModeIndex = settings.SendModeIndex;
            _timeWindowIndex = settings.TimeWindowIndex;
            _includeSubfolders = settings.IncludeSubfolders;
            _sendSmallPhotos = settings.SendSmallPhotos;
            RunOnUI(InitTimeWindowFilter);

            // Restore who receives photos before watching starts: the first scan sends right
            // away, and StartWatching saves the settings, which would drop anything not restored.
            _selectedContactUids.UnionWith(settings.SelectedContactUids);
            if (!string.IsNullOrEmpty(settings.SelectedMissionName))
            {
                AvailableMissions.Add(new SelectableMission(
                    settings.SelectedMissionName,
                    Uri.TryCreate(settings.SelectedMissionUri, UriKind.Absolute, out var u) ? u : null));
                _selectedMission = AvailableMissions[0];
            }

            if (!string.IsNullOrEmpty(settings.WatchedFolder) &&
                Directory.Exists(settings.WatchedFolder))
                StartWatching(settings.WatchedFolder);
        }

        // ── Command handlers ─────────────────────────────────────────────────────

        private void OnBrowseFolder()
        {
            using (var dlg = new System.Windows.Forms.FolderBrowserDialog
            {
                Description = "Select folder to watch for images",
                ShowNewFolderButton = false
            })
            {
                if (!string.IsNullOrEmpty(_watchedFolder))
                    dlg.SelectedPath = _watchedFolder;

                if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK)
                    return;

                StartWatching(dlg.SelectedPath);
            }
        }

        private void OnStopWatching()
        {
            _watcher.Stop();
            IsWatching = false;
            StatusText = "Stopped.";
            RunOnUI(() => Images.Clear());
        }

        private void OnRetryNoGps()
        {
            var entries = _watcher.GetTrackedEntries();
            foreach (var entry in entries)
            {
                if (entry.HasGps || entry.IsOnMap) continue;
                if (PhotoMetadataReader.TryRead(entry))
                    PostCotMarker(entry);
            }
            RefreshStatus();
        }

        private void OnRefreshContacts()
        {
            var contacts   = _contactService?.AllContacts?.ToList()
                             ?? new List<WinTak.Net.Contacts.Contact>();

            RunOnUI(() =>
            {
                foreach (var old in AvailableContacts)
                    old.PropertyChanged -= OnContactSelectionChanged;
                AvailableContacts.Clear();
                foreach (var c in contacts)
                {
                    var label = !string.IsNullOrEmpty(c.Name) ? c.Name : c.Uid;
                    var sc    = new SelectableContact(c.Uid, label)
                    {
                        IsSelected = IsContactSelected(c.Uid)
                    };
                    sc.PropertyChanged += OnContactSelectionChanged;
                    AvailableContacts.Add(sc);
                }

                if (AvailableContacts.Count == 0)
                    StatusText = "No contacts found. Ensure WinTAK is connected.";
            });
        }

        private void OnContactSelectionChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(SelectableContact.IsSelected) ||
                !(sender is SelectableContact contact)) return;

            lock (_selectedContactUids)
            {
                if (contact.IsSelected) _selectedContactUids.Add(contact.Uid);
                else                    _selectedContactUids.Remove(contact.Uid);
            }
            SaveSettings();
        }

        // The photo worker thread reads the selection while the user edits it.
        private List<string> GetSelectedContactUids()
        {
            lock (_selectedContactUids) return _selectedContactUids.ToList();
        }

        private bool IsContactSelected(string uid)
        {
            lock (_selectedContactUids) return _selectedContactUids.Contains(uid);
        }

        private void OnRefreshMissions()
        {
            Task.Run(async () =>
            {
                try
                {
                    var found = new List<SelectableMission>();
                    var connections = _communicationService
                        .GetStreamingConnections()
                        ?.Where(c => c.Connected && c.Uri != null)
                        ?? Enumerable.Empty<WinTak.Common.Commo.StreamingConnection>();

                    foreach (var conn in connections)
                    {
                        try
                        {
                            var list = await _missionsService.GetMissionsAsync(conn.Uri);
                            if (list == null) continue;
                            foreach (var m in list)
                                found.Add(new SelectableMission(m.Name, conn.Uri));
                        }
                        catch { /* server unavailable or no missions */ }
                    }

                    var s      = LoadSettings();
                    var cur    = _selectedMission;

                    RunOnUI(() =>
                    {
                        AvailableMissions.Clear();
                        foreach (var m in found)
                            AvailableMissions.Add(m);

                        // Re-select the previously saved mission if it appears in the list
                        SelectedMission = AvailableMissions.FirstOrDefault(m =>
                            m.Name == s.SelectedMissionName &&
                            (s.SelectedMissionUri == null ||
                             m.ServerUri?.ToString() == s.SelectedMissionUri))
                            ?? AvailableMissions.FirstOrDefault(m =>
                                cur != null && m.Name == cur.Name);

                        if (found.Count == 0)
                            StatusText = "No missions found. Ensure WinTAK is connected to a TAK server.";
                    });
                }
                catch (Exception ex)
                {
                    RunOnUI(() => StatusText = $"Error loading missions: {ex.Message}");
                }
            });
        }

        // ── Watcher event handlers ───────────────────────────────────────────────

        private void OnImageAdded(object sender, ImageEntry entry)
        {
            RunOnUI(() => Images.Add(entry));
            if (entry.HasGps) PostCotMarker(entry);
            RefreshStatus();
        }

        private void OnImageRemoved(object sender, string filePath)
        {
            RunOnUI(() =>
            {
                for (int i = Images.Count - 1; i >= 0; i--)
                {
                    if (string.Equals(Images[i].FilePath, filePath,
                        StringComparison.OrdinalIgnoreCase))
                    {
                        Images.RemoveAt(i);
                        break;
                    }
                }
            });
            RefreshStatus();
        }

        private void OnImageRenamed(object sender, (string OldPath, string NewPath) rename)
        {
            RunOnUI(() =>
            {
                for (int i = 0; i < Images.Count; i++)
                {
                    if (string.Equals(Images[i].FilePath, rename.OldPath,
                        StringComparison.OrdinalIgnoreCase))
                    {
                        var entry = Images[i];
                        Images.RemoveAt(i);
                        Images.Insert(i, entry);
                        break;
                    }
                }
            });
        }

        // ── CoT helpers ──────────────────────────────────────────────────────────

        private void PostCotMarker(ImageEntry entry)
        {
            if (!entry.HasGps) return;
            try
            {
                // 1. Copy image into WinTAK's attachments folder (HEIC becomes JPEG when
                //    Windows can decode it, so the attachment opens in WinTAK and on receivers)
                var attachDir  = Path.Combine(AttachmentsRoot, entry.Uid);
                var attachPath = AttachmentWriter.WriteAttachment(entry.FilePath, attachDir);

                // 2. Build CoT event
                var cotEvent = BuildEvent(entry, smallPhoto: null);

                // 3. Post to local map (always)
                _cotSender.Process(cotEvent);
                entry.IsOnMap = true;

                // 4. Network send based on selected mode, once per photo. The folder is
                //    rescanned on every start, so without this record every photo would be
                //    sent to everyone again after each restart.
                if (_sentImages.Contains(entry.ContentHash))
                    return;
                if (!SendToNetwork(cotEvent))
                    return;
                _sentImages.Add(entry.ContentHash);

                // 5. The photo follows as a second message for the same marker, so a photo that is
                //    lost, refused or can't be made never costs anyone the marker itself.
                if (!_sendSmallPhotos) return;
                var photo = SmallPhotoEncoder.TryCreate(
                    attachPath, fromHeif: HeifExifReader.IsHeifExtension(entry.FilePath));
                if (photo != null)
                    SendToNetwork(BuildEvent(entry, photo));
            }
            catch (Exception ex)
            {
                StatusText = $"Error posting marker: {ex.Message}";
            }
        }

        /// <summary>Sends per the selected mode. Returns true only if the event was handed to the network.</summary>
        private bool SendToNetwork(CotEvent cotEvent)
        {
            try
            {
                switch (CurrentSendMode)
                {
                    case SendMode.Broadcast:
                        _communicationService.BroadcastCot(cotEvent.ToXml());
                        return true;

                    case SendMode.SelectedContacts:
                        var uids = GetSelectedContactUids();
                        if (uids.Count == 0) return false;
                        _communicationService.SendCot(uids, cotEvent.ToXml());
                        return true;

                    case SendMode.DataSyncMission:
                        if (_selectedMission == null) return false;
                        _missionCotSender.SendCoTToServerMissionDest(
                            null,                        // null = all connected streams
                            _selectedMission.Name,
                            cotEvent.ToXml().OuterXml);
                        return true;

                    case SendMode.None:
                    default:
                        return false;
                }
            }
            catch (Exception ex)
            {
                StatusText = $"Send error: {ex.Message}";
                return false;
            }
        }

        private static CotEvent BuildEvent(ImageEntry entry, byte[] smallPhoto)
        {
            var now = DateTime.UtcNow;
            var geoPoint = new GeoPoint(
                entry.Latitude.Value,
                entry.Longitude.Value,
                entry.AltitudeHae,
                AltitudeReference.HAE);

            return new CotEvent(
                uid:    entry.Uid,
                type:   CotType,
                vers:   CotEvent.VERSION_2_0,
                point:  new CotPoint(geoPoint),
                time:   new CoordinatedTime(now),
                start:  new CoordinatedTime(now),
                stale:  new CoordinatedTime(now + MarkerStaleness),
                how:    CotEvent.HOW_MACHINE_GENERATED,
                detail: BuildDetail(entry, smallPhoto),
                opex:   null,
                qos:    null,
                access: null);
        }

        private static CotDetail BuildDetail(ImageEntry entry, byte[] smallPhoto)
        {
            var detail = new CotDetail();

            var contact = new CotItem("contact");
            contact.SetAttribute("callsign", Path.GetFileNameWithoutExtension(entry.FileName));
            detail.AddChild(contact);

            var remarks = new CotItem("remarks");
            remarks.InnerText = entry.FileName;
            detail.AddChild(remarks);

            if (smallPhoto != null)
            {
                var image = new CotItem(SmallPhoto.DetailName);
                image.SetAttribute("mime", SmallPhoto.MimeType);
                image.InnerText = Convert.ToBase64String(smallPhoto);
                detail.AddChild(image);
            }

            return detail;
        }

        // ── Misc helpers ─────────────────────────────────────────────────────────

        private void StartWatching(string folderPath)
        {
            try
            {
                // Clear first: photos start arriving as soon as the watcher does.
                RunOnUI(() => Images.Clear());
                _watcher.Start(folderPath, _includeSubfolders);
                WatchedFolder = folderPath;
                IsWatching    = true;
                StatusText    = $"Watching: {folderPath}";
                SaveSettings();
            }
            catch (Exception ex)
            {
                StatusText = $"Error: {ex.Message}";
            }
        }

        // ── Settings persistence ──────────────────────────────────────────────────

        private sealed class SyncSettings
        {
            public string       WatchedFolder        { get; set; }
            public int          SendModeIndex        { get; set; } = 0;
            public List<string> SelectedContactUids  { get; set; } = new List<string>();
            public string       SelectedMissionName  { get; set; }
            public string       SelectedMissionUri   { get; set; }
            public int          TimeWindowIndex      { get; set; }
            public bool         IncludeSubfolders    { get; set; }
            public bool         SendSmallPhotos      { get; set; } = true;
        }

        private void SaveSettings()
        {
            try
            {
                var doc  = new XmlDocument();
                var root = doc.CreateElement("ImageFolderSyncSettings");
                doc.AppendChild(root);

                void AddEl(string tag, string val)
                {
                    var el = doc.CreateElement(tag);
                    el.InnerText = val ?? string.Empty;
                    root.AppendChild(el);
                }

                AddEl("WatchedFolder", _watchedFolder);
                AddEl("SendModeIndex", _sendModeIndex.ToString());
                AddEl("TimeWindowIndex", _timeWindowIndex.ToString());
                AddEl("IncludeSubfolders", _includeSubfolders.ToString());
                AddEl("SendSmallPhotos", _sendSmallPhotos.ToString());

                var uidsEl = doc.CreateElement("SelectedContactUids");
                foreach (var uid in GetSelectedContactUids())
                {
                    var el = doc.CreateElement("Uid");
                    el.InnerText = uid;
                    uidsEl.AppendChild(el);
                }
                root.AppendChild(uidsEl);

                if (_selectedMission != null)
                {
                    AddEl("SelectedMissionName", _selectedMission.Name);
                    AddEl("SelectedMissionUri",  _selectedMission.ServerUri?.ToString());
                }

                doc.Save(SettingsPath);
            }
            catch { /* non-fatal */ }
        }

        private static SyncSettings LoadSettings()
        {
            var s = new SyncSettings();
            if (!File.Exists(SettingsPath)) return s;
            try
            {
                var doc = new XmlDocument();
                doc.Load(SettingsPath);
                var root = doc.DocumentElement;
                if (root == null) return s;

                s.WatchedFolder = root["WatchedFolder"]?.InnerText?.Trim();
                if (int.TryParse(root["SendModeIndex"]?.InnerText, out int mode))
                    s.SendModeIndex = mode;
                if (int.TryParse(root["TimeWindowIndex"]?.InnerText, out int window) &&
                    window >= 0 && window < TimeWindow.Options.Count)
                    s.TimeWindowIndex = window;
                if (bool.TryParse(root["IncludeSubfolders"]?.InnerText, out bool subfolders))
                    s.IncludeSubfolders = subfolders;
                if (bool.TryParse(root["SendSmallPhotos"]?.InnerText, out bool smallPhotos))
                    s.SendSmallPhotos = smallPhotos;

                var uidsEl = root["SelectedContactUids"];
                if (uidsEl != null)
                    foreach (XmlElement uid in uidsEl.SelectNodes("Uid"))
                        s.SelectedContactUids.Add(uid.InnerText);

                s.SelectedMissionName = root["SelectedMissionName"]?.InnerText?.Trim();
                s.SelectedMissionUri  = root["SelectedMissionUri"]?.InnerText?.Trim();

                return s;
            }
            catch
            {
                // Legacy: plain-text file containing just a folder path
                try
                {
                    var text = File.ReadAllText(SettingsPath).Trim();
                    if (Directory.Exists(text)) s.WatchedFolder = text;
                }
                catch { }
                return s;
            }
        }

        private void RefreshStatus()
        {
            if (!IsWatching) return;
            int total = Images.Count, onMap = 0, noGps = 0;
            foreach (var img in _watcher.GetTrackedEntries())
            {
                if (img.IsOnMap)      onMap++;
                else if (!img.HasGps) noGps++;
            }
            StatusText =
                $"Watching \u2022 {total} images \u2022 {onMap} on map" +
                (noGps > 0 ? $" \u2022 {noGps} missing GPS" : string.Empty);
        }

        private static void RunOnUI(Action action)
        {
            if (Application.Current?.Dispatcher == null) { action(); return; }
            if (Application.Current.Dispatcher.CheckAccess()) action();
            else Application.Current.Dispatcher.Invoke(action);
        }

        private void RaisePropertyChanged(string propertyName) =>
            OnPropertyChanged(new PropertyChangedEventArgs(propertyName));

        // ── IDisposable ──────────────────────────────────────────────────────────

        public void Dispose()
        {
            _watcher.ImageAdded   -= OnImageAdded;
            _watcher.ImageRemoved -= OnImageRemoved;
            _watcher.ImageRenamed -= OnImageRenamed;
            _watcher.Dispose();
            _timeWindowTimer?.Stop();

            foreach (var c in AvailableContacts)
                c.PropertyChanged -= OnContactSelectionChanged;
        }
    }

    // ── Minimal ICommand ──────────────────────────────────────────────────────────

    internal sealed class RelayCommand : ICommand
    {
        private readonly Action      _execute;
        private readonly Func<bool>  _canExecute;

        public RelayCommand(Action execute, Func<bool> canExecute = null)
        {
            _execute    = execute ?? throw new ArgumentNullException(nameof(execute));
            _canExecute = canExecute;
        }

        public event EventHandler CanExecuteChanged
        {
            add    => System.Windows.Input.CommandManager.RequerySuggested += value;
            remove => System.Windows.Input.CommandManager.RequerySuggested -= value;
        }

        public bool CanExecute(object parameter) => _canExecute?.Invoke() ?? true;
        public void Execute(object parameter)     => _execute();
    }
}
