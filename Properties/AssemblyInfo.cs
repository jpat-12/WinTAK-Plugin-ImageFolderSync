using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;

[assembly: AssemblyTitle("ImageFolderSync")]
[assembly: AssemblyDescription("Watches a folder and syncs GPS-tagged images to the WinTAK map")]
[assembly: AssemblyCompany("")]
[assembly: AssemblyProduct("ImageFolderSync")]
[assembly: AssemblyCopyright("Copyright © 2026")]
[assembly: ComVisible(false)]
[assembly: AssemblyVersion("1.1.2.0")]
[assembly: AssemblyFileVersion("1.1.2.0")]

// ── WinTAK plugin identity attributes ────────────────────────────────────────
// These are what WinTAK reads to validate and display the plugin.
// TakSdkVersion MUST match the installed WinTAK version or the plugin
// will be rejected as "Not a valid Plugin". The build writes it from the
// WinTakSdkVersion property (WriteTakSdkVersion target in ImageFolderSync.csproj).
[assembly: WinTak.Framework.PluginName("Image Folder Sync")]
[assembly: WinTak.Framework.PluginDescription("Watches a folder and automatically places GPS-tagged photos as markers on the WinTAK map.")]
