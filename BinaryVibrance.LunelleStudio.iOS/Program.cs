using BinaryVibrance.Kaldra.Core.Hosting;
using BinaryVibrance.LunelleStudio;
using BinaryVibrance.LunelleStudio.App;
using BinaryVibrance.Sirrow.iOS;

// Lunelle Studio on an iPhone or iPad: the project opened last, or the showcase, made the first time in the app's
// Documents folder ("Lunelle Studio" there, StudioHome), always as music files alone. UIKit takes the process from
// KaldraApplication.Run and never gives it back.
IOSAudio.Register(); // the music's output, which the app opens as it loads (AudioOutput.Open)
var project = StudioHome.StartingProject(StudioSettings.Load(DiskFiles.Instance).LastProject, DiskFiles.Instance);
Console.WriteLine($"[workbench] {project}");
KaldraApplication.Run(new WorkbenchApp(project, filesAlone: true), args);
