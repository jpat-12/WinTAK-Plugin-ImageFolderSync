using System.ComponentModel.Composition;
using System.Windows.Controls;

namespace ImageFolderSync.Views
{
    /// <summary>
    /// Code-behind for the Image Folder Sync dock-pane view.
    /// All logic lives in <see cref="ViewModels.ImageSyncDockPane"/>.
    /// </summary>
    [Export]
    public partial class ImageSyncView : UserControl
    {
        public ImageSyncView()
        {
            InitializeComponent();
        }
    }
}
