using MatboHub.Services;

namespace HubLogic;

// The motion gate: what stops the Hub's motion, and in what order. The reasons are read from the
// system by the shell; this is the decision on top of them, and both shells make the same one.
public static class MotionRulesTests
{
    public static void All()
    {
        T.Run("nothing in the way means the motion runs", () =>
        {
            T.Eq(MotionReason.None, MotionRules.Decide(false, false, false, false), "no reason");
            T.True(!MotionRules.Paused(MotionReason.None), "not paused");
        });

        T.Run("each state on its own stops it", () =>
        {
            T.Eq(MotionReason.Locked, MotionRules.Decide(true, false, false, false), "locked");
            T.Eq(MotionReason.Hidden, MotionRules.Decide(false, true, false, false), "hidden");
            T.Eq(MotionReason.FullScreen, MotionRules.Decide(false, false, true, false), "fullscreen");
            T.Eq(MotionReason.Battery, MotionRules.Decide(false, false, false, true), "battery");
            foreach (var reason in new[] { MotionReason.Locked, MotionReason.Hidden, MotionReason.FullScreen, MotionReason.Battery })
                T.True(MotionRules.Paused(reason), reason + " pauses");
        });

        T.Run("the strongest reason is the one that is reported", () =>
        {
            T.Eq(MotionReason.Locked, MotionRules.Decide(true, true, true, true), "locked wins over all");
            T.Eq(MotionReason.Hidden, MotionRules.Decide(false, true, true, true), "hidden wins over fullscreen and battery");
            T.Eq(MotionReason.FullScreen, MotionRules.Decide(false, false, true, true), "fullscreen wins over battery");
        });

        T.Run("the words are the same on both shells", () =>
        {
            T.Eq("locked", MotionRules.Key(MotionReason.Locked), "locked");
            T.Eq("tray", MotionRules.Key(MotionReason.Hidden), "tray");
            T.Eq("fullscreen", MotionRules.Key(MotionReason.FullScreen), "fullscreen");
            T.Eq("battery", MotionRules.Key(MotionReason.Battery), "battery");
            T.Eq("on", MotionRules.Key(MotionReason.None), "on");
        });

        T.Run("a machine with no battery is never on battery", () =>
        {
            T.True(!MotionRules.OnBattery(1, 255), "on the power line");
            T.True(!MotionRules.OnBattery(255, 255), "unknown");
            T.True(!MotionRules.OnBattery(0, 128), "no system battery");
            T.True(MotionRules.OnBattery(0, 1), "on the battery");
        });

        T.Run("the Hub's own fullscreen page still moves", () =>
        {
            T.True(!MotionRules.FullScreenFrom(3, hubInFront: true), "the Hub is in front");
            T.True(MotionRules.FullScreenFrom(3, hubInFront: false), "another app is fullscreen");
            T.True(MotionRules.FullScreenFrom(2, hubInFront: false), "busy");
            T.True(!MotionRules.FullScreenFrom(1, hubInFront: false), "normal");
        });
    }
}
