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
BuiltAppsTextTests.All();
ReleasePagesTests.All();
PerfLineTests.All();
RenameMigrationTests.All();

Console.WriteLine($"\n{T.Passed} passed, {T.Failures} failed");
return T.Failures == 0 ? 0 : 1;
