using HubLogic;

PendingMarkerTests.All();
AppActivityTests.All();
UxpCacheTests.All();
SceneOverridesTests.All();
PanelFolderSyncTests.All();
AutoAttemptsTests.All();
ReportQueueTests.All();
LaunchWatchTests.All();
PanelDataLocatorTests.All();
PanelThumbKeysTests.All();
SafeFileTests.All();
LibraryTextTests.All();
IdleReadTests.All();
DownloadEngineTests.All();
VersionUtilTests.All();
PerfLineTests.All();
RenameMigrationTests.All();
PaletteTests.All();
JourneyTests.All();
BuilderTests.All();
MotionRulesTests.All();
SafeStartTests.All();
StageTests.All();

Console.WriteLine($"\n{T.Passed} passed, {T.Failures} failed");
return T.Failures == 0 ? 0 : 1;
