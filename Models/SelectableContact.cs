using System.ComponentModel;

namespace ImageFolderSync.Models
{
    /// <summary>
    /// Wraps a WinTAK contact for display in the auto-send contacts list.
    /// Implements INotifyPropertyChanged so the CheckBox binding stays live.
    /// </summary>
    public class SelectableContact : INotifyPropertyChanged
    {
        public string Uid      { get; }
        public string Callsign { get; }

        private bool _isSelected;
        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected == value) return;
                _isSelected = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        public SelectableContact(string uid, string callsign)
        {
            Uid      = uid;
            Callsign = callsign;
        }

        public override string ToString() => Callsign;
    }
}
