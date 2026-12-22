using System;
using Windows.Networking.Connectivity;

namespace MatboHub.Services;

/// <summary>
/// Whether the connection the machine is on is one the person pays for by the byte. He is on a
/// limited data bundle, so a background update must not start on a connection Windows itself has
/// marked as metered: the Hub waits, says how big the release is, and downloads when he asks or
/// when the machine is back on a normal connection.
///
/// The answer is read from Windows every time it is asked, never remembered: a laptop that moves
/// from a phone hotspot to home Wi-Fi changes its mind in the middle of a check.
/// </summary>
public static class Metered
{
    private static bool? _lastAnswer;

    public static bool IsMetered()
    {
        try
        {
            var profile = NetworkInformation.GetInternetConnectionProfile();
            if (profile is null)
            {
                // No connection at all: nothing is going to be downloaded, so "metered" changes
                // nothing. The offline path already holds the update back.
                return false;
            }

            var cost = profile.GetConnectionCost();
            if (cost is null) return false;

            var metered = cost.NetworkCostType == NetworkCostType.Fixed ||
                          cost.NetworkCostType == NetworkCostType.Variable;

            if (metered && _lastAnswer != true)
            {
                Log.Info($"Metered: the connection is marked {cost.NetworkCostType}" +
                         (cost.OverDataLimit ? ", and the data limit is passed" : cost.ApproachingDataLimit ? ", and the data limit is close" : ""));
            }

            _lastAnswer = metered;
            return metered;
        }
        catch (Exception ex)
        {
            // An answer that cannot be read is not a reason to hold an update back for ever.
            Log.Warn($"Metered: the connection cost could not be read ({ex.Message})");
            return false;
        }
    }
}
