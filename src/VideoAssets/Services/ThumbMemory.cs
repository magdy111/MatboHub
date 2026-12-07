using System;
using System.Collections.Concurrent;

namespace VideoAssets.Services
{
    /// <summary>
    /// The thumbnails held in memory, with a failure remembered only for a while. A picture
    /// that could not be made once - the file was open in another program, the drive was
    /// asleep - used to be remembered as "no picture" for the rest of the run, so it never
    /// appeared until the app was restarted.
    /// </summary>
    public sealed class ThumbMemory<T> where T : class
    {
        public static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(2);

        private readonly ConcurrentDictionary<string, T> _known = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, DateTime> _failed = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// True when the answer is already known: a picture to use, or a failure still fresh
        /// enough that trying again would only repeat it.
        /// </summary>
        public bool TryGet(string key, DateTime now, out T? value)
        {
            value = null;
            if (_known.TryGetValue(key, out var hit)) { value = hit; return true; }
            return _failed.TryGetValue(key, out var at) && now - at < RetryAfter;
        }

        public void Succeeded(string key, T value)
        {
            _failed.TryRemove(key, out _);
            _known[key] = value;
        }

        public void Failed(string key, DateTime now) => _failed[key] = now;

        public void Clear()
        {
            _known.Clear();
            _failed.Clear();
        }
    }
}
