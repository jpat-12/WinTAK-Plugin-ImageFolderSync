using System;
using System.Collections.Generic;
using System.ComponentModel.Composition;
using System.IO;
using System.Threading;
using Prism.Mef.Modularity;
using Prism.Modularity;
using WinTak.Common.CoT;
using WinTak.Common.Time;
using WinTak.CursorOnTarget.Services;
using ImageFolderSync.Services;

namespace ImageFolderSync
{
    /// <summary>
    /// MEF module entry point for the Image Folder Sync plugin.
    /// WinTAK calls <see cref="Initialize"/> once at startup.
    ///
    /// Secondary responsibility: incoming image CoT (<c>b-i-x-i</c>). WinTAK's
    /// <c>CoTImageInterceptor</c> throws <c>KeyNotFoundException</c> when it receives
    /// one from a sender that is not in its local units dictionary, so the event is
    /// kept away from it. Instead of dropping the photo, this module saves the inline
    /// image as an attachment and plots a marker for it on the local map.
    ///
    /// Markers sent by this plugin on another WinTAK carry a small photo the same way, in an
    /// ordinary marker. WinTAK draws the marker; this module only saves the photo beside it.
    /// </summary>
    [ModuleExport(typeof(ImageSyncModule),
        InitializationMode = InitializationMode.WhenAvailable)]
    public class ImageSyncModule : IModule
    {
        private const string ImageCotType  = "b-i-x-i";
        private const string MarkerCotType = "a-u-G";

        private static readonly string LogPath =
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "WinTAK", "Logs", "ImageFolderSync-debug.txt");

        private static readonly string AttachmentsRoot =
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "WinTAK", "attachments");

        private static readonly TimeSpan IncomingMarkerStaleness = TimeSpan.FromDays(1);

        // The same event can arrive on both PreviewMessageReceived and MessageReceived;
        // handle each uid once within this window.
        private static readonly TimeSpan DuplicateWindow = TimeSpan.FromSeconds(10);

        private readonly ICotMessageReceiver _cotReceiver;
        private readonly ICotMessageSender   _cotSender;
        private readonly Dictionary<string, DateTime> _recentlyHandled =
            new Dictionary<string, DateTime>(StringComparer.Ordinal);
        private readonly object _lock = new object();

        [ImportingConstructor]
        public ImageSyncModule(ICotMessageReceiver cotReceiver, ICotMessageSender cotSender)
        {
            _cotReceiver = cotReceiver;
            _cotSender   = cotSender;
        }

        public void Initialize()
        {
            _cotReceiver.PreviewMessageReceived += OnImageCot;
            _cotReceiver.MessageReceived        += OnImageCot;
            _cotReceiver.MessageReceived        += OnMarkerCot;
        }

        // Leaves the event for WinTAK to handle: only the photo inside it is saved here.
        private void OnMarkerCot(object sender, CoTMessageArgument args)
        {
            if (args == null || args.Type != MarkerCotType) return;

            var evt = args.CotEvent;
            var base64 = evt?.Detail?.GetFirstChildByName(SmallPhoto.DetailName)?.InnerText;
            if (string.IsNullOrEmpty(base64) || string.IsNullOrEmpty(evt.Uid)) return;

            var uid = evt.Uid;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    // A mission can send our own photo back, or the same one again after a reconnect.
                    if (IncomingImage.HasAttachment(AttachmentsRoot, uid)) return;
                    var bytes = IncomingImage.TryDecode(base64, out var extension);
                    if (bytes != null) IncomingImage.Save(AttachmentsRoot, uid, bytes, extension);
                }
                catch (Exception ex)
                {
                    Log("Could not save the photo of marker uid=" + uid + ": " + ex.Message);
                }
            });
        }

        private void OnImageCot(object sender, CoTMessageArgument args)
        {
            if (args == null || args.Type != ImageCotType) return;

            // Keep the event away from CoTImageInterceptor (see class remarks). ServiceUri
            // may be null even for network-delivered events depending on how DataSync
            // injects them, so this does not filter by ServiceUri.
            args.Handled = true;

            var evt = args.CotEvent;
            if (evt == null || string.IsNullOrEmpty(evt.Uid) || !FirstTimeSeen(evt.Uid)) return;

            ThreadPool.QueueUserWorkItem(_ => ShowIncomingImage(evt));
        }

        private bool FirstTimeSeen(string uid)
        {
            var now = DateTime.UtcNow;
            lock (_lock)
            {
                if (_recentlyHandled.TryGetValue(uid, out var last) && now - last < DuplicateWindow)
                    return false;
                _recentlyHandled[uid] = now;

                if (_recentlyHandled.Count > 256)
                {
                    var expired = new List<string>();
                    foreach (var kv in _recentlyHandled)
                        if (now - kv.Value >= DuplicateWindow) expired.Add(kv.Key);
                    foreach (var key in expired) _recentlyHandled.Remove(key);
                }
                return true;
            }
        }

        private void ShowIncomingImage(CotEvent evt)
        {
            try
            {
                var detail   = evt.Detail;
                var callsign = detail?.GetFirstChildByName("contact")?.GetAttribute("callsign");
                var from     = detail?.GetFirstChildByName("link")?.GetAttribute("parent_callsign");
                var remarks  = detail?.GetFirstChildByName("remarks")?.InnerText;
                var base64   = detail?.GetFirstChildByName("image")?.InnerText;

                string savedPath = null;
                if (!string.IsNullOrEmpty(base64))
                {
                    var bytes = IncomingImage.TryDecode(base64, out var extension);
                    if (bytes != null)
                        savedPath = IncomingImage.Save(AttachmentsRoot, evt.Uid, bytes, extension);
                    else
                        Log("Ignored image data that is not a JPEG/PNG under the size limit, uid=" + evt.Uid);
                }

                var markerDetail = new CotDetail();

                var contact = new CotItem("contact");
                contact.SetAttribute("callsign", string.IsNullOrEmpty(callsign) ? "Image" : callsign);
                markerDetail.AddChild(contact);

                var text = remarks ?? string.Empty;
                if (!string.IsNullOrEmpty(from))
                    text = (text.Length > 0 ? text + "\n" : string.Empty) + "Photo from " + from;
                if (savedPath == null)
                    text = (text.Length > 0 ? text + "\n" : string.Empty) + "(no photo attached)";
                var remarksItem = new CotItem("remarks");
                remarksItem.InnerText = text;
                markerDetail.AddChild(remarksItem);

                var now = DateTime.UtcNow;
                var marker = new CotEvent(
                    uid:    evt.Uid,
                    type:   MarkerCotType,
                    vers:   CotEvent.VERSION_2_0,
                    point:  evt.Point,
                    time:   new CoordinatedTime(now),
                    start:  new CoordinatedTime(now),
                    stale:  new CoordinatedTime(now + IncomingMarkerStaleness),
                    how:    string.IsNullOrEmpty(evt.How) ? CotEvent.HOW_MACHINE_GENERATED : evt.How,
                    detail: markerDetail,
                    opex:   null,
                    qos:    null,
                    access: null);

                // Local map only: this is someone else's photo, it is not re-sent.
                _cotSender.Process(marker);
            }
            catch (Exception ex)
            {
                Log("Could not show incoming image uid=" + evt.Uid + ": " + ex.Message);
            }
        }

        private static void Log(string msg)
        {
            try
            {
                File.AppendAllText(LogPath,
                    $"[{DateTime.Now:HH:mm:ss.fff}] ImageFolderSync: {msg}{Environment.NewLine}");
            }
            catch { /* non-fatal */ }
        }
    }
}
