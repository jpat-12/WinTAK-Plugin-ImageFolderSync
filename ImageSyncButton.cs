using System.ComponentModel.Composition;
using WinTak.Framework.Docking;
using WinTak.Framework.Tools;
using WinTak.Framework.Tools.Attributes;
using ImageFolderSync.ViewModels;
using ImageFolderSync.Views;

namespace ImageFolderSync
{
    /// <summary>
    /// Ribbon toolbar button that opens (or focuses) the Image Folder Sync pane.
    /// Decorated with [Button] so WinTAK discovers it via MEF and adds it to the ribbon.
    /// </summary>
    [Button(
        ID,
        "Image Folder Sync",
        LargeImage = "pack://application:,,,/ImageFolderSync;component/Assets/Large.png",
        SmallImage = "pack://application:,,,/ImageFolderSync;component/Assets/Small.png",
        ToolTip    = "Watch a folder and sync photos to the map",
        Tab        = "Home",
        TabGroup   = "VISTA Tools")]
    [Export(typeof(Button))]
    public class ImageSyncButton : Button
    {
        internal const string ID = "ImageFolderSync_ImageSyncButton";

        private readonly IDockingManager _dockingManager;

        [ImportingConstructor]
        public ImageSyncButton(IDockingManager dockingManager)
        {
            _dockingManager = dockingManager;
        }

        protected override void OnClick()
        {
            _dockingManager.GetDockPane(ImageSyncDockPane.ID)?.Activate();
        }
    }
}
