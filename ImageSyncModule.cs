using System;
using System.ComponentModel.Composition;
using System.IO;
using Prism.Mef.Modularity;
using Prism.Modularity;
using WinTak.Common.CoT;
using WinTak.CursorOnTarget.Services;

namespace ImageFolderSync
{
    /// <summary>
    /// MEF module entry point for the Image Folder Sync plugin.
    /// WinTAK calls <see cref="Initialize"/> once at startup.
    ///
    /// Secondary responsibility: guard against a WinTAK bug where
    /// <c>CoTImageInterceptor</c> throws <c>KeyNotFoundException</c> when it
    /// receives a <c>b-i-x-i</c> CoT event from an external TAK server whose
    /// sender unit is not present in the local units dictionary.
    /// </summary>
    [ModuleExport(typeof(ImageSyncModule),
        InitializationMode = InitializationMode.WhenAvailable)]
    public class ImageSyncModule : IModule
    {
        private static readonly string LogPath =
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "WinTAK", "Logs", "ImageFolderSync-debug.txt");

        private readonly ICotMessageReceiver _cotReceiver;

        [ImportingConstructor]
        public ImageSyncModule(ICotMessageReceiver cotReceiver)
        {
            _cotReceiver = cotReceiver;
            DebugLog("Module constructed, receiver: " + (cotReceiver == null ? "NULL" : cotReceiver.GetType().FullName));
        }

        public void Initialize()
        {
            DebugLog("Initialize() called — subscribing to PreviewMessageReceived and MessageReceived");
            _cotReceiver.PreviewMessageReceived += OnBixiGuard;
            _cotReceiver.MessageReceived        += OnBixiGuard;
        }

        private static void OnBixiGuard(object sender, CoTMessageArgument args)
        {
            // Log every event type so we can confirm the pipeline is reached
            if (args.Type == "b-i-x-i")
            {
                // Block ALL b-i-x-i events — CoTImageInterceptor crashes on any it
                // did not generate itself (KeyNotFoundException on sender unit lookup).
                // ServiceUri may be null even for network-delivered events depending
                // on how DataSync injects them, so don't filter by ServiceUri.
                args.Handled = true;
                DebugLog("Blocked b-i-x-i uid=" + args.Uid + " svc=" + args.ServiceUri);
            }
        }

        private static void DebugLog(string msg)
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
