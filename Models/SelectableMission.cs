using System;

namespace ImageFolderSync.Models
{
    /// <summary>
    /// Wraps a DataSync mission for display in the auto-send mission picker.
    /// </summary>
    public class SelectableMission
    {
        public string Name      { get; }
        public Uri    ServerUri { get; }

        /// <summary>Label shown in the ComboBox: "server-host / mission-name".</summary>
        public string DisplayName =>
            $"{ServerUri?.Host ?? "?"} / {Name}";

        public SelectableMission(string name, Uri serverUri)
        {
            Name      = name;
            ServerUri = serverUri;
        }

        public override string ToString() => DisplayName;
    }
}
