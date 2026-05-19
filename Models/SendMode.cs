namespace ImageFolderSync.Models
{
    public enum SendMode
    {
        None            = 0,  // local map only — no network send
        Broadcast       = 1,  // broadcast to all TAK server outputs (existing behaviour)
        SelectedContacts = 2,  // unicast to checked contacts
        DataSyncMission = 3   // push CoT into a DataSync mission feed
    }
}
