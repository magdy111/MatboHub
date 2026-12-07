using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace MatboHub.Services;

/// <summary>
/// The hardware the Hub is running on, as plain "key: value" lines for a report.
///
/// Everything here is read from the registry and from Windows itself through P/Invoke: no
/// package, no WMI query, no service. Hardware only - no machine name, no user name, no serial
/// numbers, no MAC address, no disk serial - because the report is meant to be shared.
///
/// Every read is guarded: a missing key on an unusual machine costs a line, never the report.
/// </summary>
public static class Hardware
{
    /// <summary>The lines that go into the report, in a fixed order so two reports compare.</summary>
    public static List<string> Lines()
    {
        var lines = new List<string>();
        Cpu(lines);
        Memory(lines);
        Graphics(lines);
        Board(lines);
        Disks(lines);
        Display(lines);
        Virtual(lines);
        return lines;
    }

    // ---- processor ---------------------------------------------------------------

    private static void Cpu(List<string> lines)
    {
        var model = "";
        var mhz = 0;

        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(
                @"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            if (key is not null)
            {
                model = (key.GetValue("ProcessorNameString") as string ?? "").Trim();
                if (key.GetValue("~MHz") is int speed) mhz = speed;
            }
        }
        catch (Exception)
        {
            // an unusual machine: the model stays empty
        }

        if (model.Length > 0) lines.Add("cpu: " + Squash(model));
        if (mhz > 0) lines.Add("cpu clock: " + mhz.ToString(CultureInfo.InvariantCulture) + " MHz");

        var cores = PhysicalCores();
        if (cores > 0) lines.Add("cpu cores: " + cores);
        lines.Add("cpu threads: " + Environment.ProcessorCount);
    }

    /// <summary>
    /// The number of physical cores. GetLogicalProcessorInformationEx returns one record per
    /// core, each with its own size at offset 4, so the buffer is walked by those sizes.
    /// </summary>
    private static int PhysicalCores()
    {
        try
        {
            uint length = 0;
            GetLogicalProcessorInformationEx(RelationProcessorCore, IntPtr.Zero, ref length);
            if (length == 0) return 0;

            var buffer = Marshal.AllocHGlobal((int)length);
            try
            {
                if (!GetLogicalProcessorInformationEx(RelationProcessorCore, buffer, ref length)) return 0;

                var count = 0;
                var offset = 0;
                while (offset + 8 <= (int)length)
                {
                    var relationship = Marshal.ReadInt32(buffer, offset);
                    var size = (int)Marshal.ReadInt32(buffer, offset + 4);
                    if (size <= 0) break;
                    if (relationship == RelationProcessorCore) count++;
                    offset += size;
                }

                return count;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        catch (Exception)
        {
            return 0;
        }
    }

    private const int RelationProcessorCore = 0;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetLogicalProcessorInformationEx(int relationshipType, IntPtr buffer, ref uint length);

    // ---- memory ------------------------------------------------------------------

    private static void Memory(List<string> lines)
    {
        try
        {
            var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
            if (!GlobalMemoryStatusEx(ref status)) return;

            lines.Add("ram total: " + Gigabytes((long)status.TotalPhysical));
            lines.Add("ram free: " + Gigabytes((long)status.AvailablePhysical));
            lines.Add("ram in use: " + status.LoadPercent + "%");
        }
        catch (Exception)
        {
            // no memory line rather than a failed report
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length;
        public uint LoadPercent;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus buffer);

    // ---- graphics ----------------------------------------------------------------

    /// <summary>
    /// Every display adapter, with its driver and its memory. The class key holds one numbered
    /// subkey per adapter; the video key under CurrentControlSet\Control\Video holds the same
    /// adapters again and is where the memory size usually is.
    /// </summary>
    private static void Graphics(List<string> lines)
    {
        var memories = VideoMemory();

        try
        {
            using var classKey = Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");

            if (classKey is null)
            {
                lines.Add("gpu: could not be read");
                return;
            }

            var index = 0;
            foreach (var name in classKey.GetSubKeyNames().OrderBy(n => n, StringComparer.Ordinal))
            {
                if (name.Length != 4 || !name.All(char.IsDigit)) continue;

                using var adapter = classKey.OpenSubKey(name);
                if (adapter is null) continue;

                var model = (adapter.GetValue("DriverDesc") as string ?? "").Trim();
                if (model.Length == 0) continue;

                var driver = (adapter.GetValue("DriverVersion") as string ?? "").Trim();
                var date = Date(adapter.GetValue("DriverDate"));

                var text = new StringBuilder("gpu" + index + ": " + Squash(model));
                if (driver.Length > 0) text.Append(" | driver " + driver);
                if (date.Length > 0) text.Append(" | " + date);

                if (memories.TryGetValue(Squash(model), out var vram)) text.Append(" | vram " + vram);
                else
                {
                    var own = Bytes(adapter.GetValue("HardwareInformation.qwMemorySize"));
                    if (own.Length > 0) text.Append(" | vram " + own);
                }

                lines.Add(text.ToString());
                index++;
            }

            if (index == 0) lines.Add("gpu: none reported by Windows");
        }
        catch (Exception ex)
        {
            lines.Add("gpu: could not be read (" + ex.GetType().Name + ")");
        }
    }

    /// <summary>Model name to memory size, read from the video key, which reports it as 8 bytes.</summary>
    private static Dictionary<string, string> VideoMemory()
    {
        var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var video = Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Control\Video");

            if (video is null) return found;

            foreach (var guid in video.GetSubKeyNames())
            {
                using var adapterKey = video.OpenSubKey(guid + @"\0000");
                if (adapterKey is null) continue;

                var model = Squash(adapterKey.GetValue("DriverDesc") as string ?? "");
                if (model.Length == 0 || found.ContainsKey(model)) continue;

                var size = Bytes(adapterKey.GetValue("HardwareInformation.qwMemorySize"));
                if (size.Length > 0) found[model] = size;
            }
        }
        catch (Exception)
        {
            // the class key still carries the rest
        }

        return found;
    }

    /// <summary>A registry memory size, which Windows writes as eight bytes, in gigabytes.</summary>
    private static string Bytes(object? value)
    {
        try
        {
            switch (value)
            {
                case byte[] raw when raw.Length >= 8:
                    return Gigabytes((long)BitConverter.ToUInt64(raw, 0));
                case long number when number > 0:
                    return Gigabytes(number);
                case int number when number > 0:
                    return Gigabytes(number);
            }
        }
        catch (Exception)
        {
            // unreadable is the same as absent here
        }

        return "";
    }

    /// <summary>A driver date, which Windows writes either as text or as a file time.</summary>
    private static string Date(object? value)
    {
        try
        {
            switch (value)
            {
                case string text when text.Trim().Length > 0:
                    return Squash(text);
                case byte[] raw when raw.Length >= 8:
                    return DateTime.FromFileTimeUtc(BitConverter.ToInt64(raw, 0)).ToString("yyyy-MM-dd");
            }
        }
        catch (Exception)
        {
            // no date line
        }

        return "";
    }

    // ---- board and firmware ------------------------------------------------------

    private static void Board(List<string> lines)
    {
        try
        {
            using var bios = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
            if (bios is null) return;

            var board = Join(bios.GetValue("BaseBoardManufacturer") as string,
                             bios.GetValue("BaseBoardProduct") as string);
            if (board.Length > 0) lines.Add("board: " + board);

            var firmware = Join(bios.GetValue("BIOSVendor") as string,
                                bios.GetValue("BIOSVersion") as string);
            var released = Squash(bios.GetValue("BIOSReleaseDate") as string ?? "");
            if (released.Length > 0) firmware = firmware.Length > 0 ? firmware + " | " + released : released;
            if (firmware.Length > 0) lines.Add("bios: " + firmware);
        }
        catch (Exception)
        {
            // no board lines
        }
    }

    // ---- disks -------------------------------------------------------------------

    /// <summary>Every fixed drive with its size and its free space, which is what a failed install needs.</summary>
    private static void Disks(List<string> lines)
    {
        try
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                if (drive.DriveType != DriveType.Fixed) continue;

                string label;
                try
                {
                    if (!drive.IsReady) continue;
                    label = drive.Name.TrimEnd('\\') + " " + Gigabytes(drive.TotalSize) +
                            " | free " + Gigabytes(drive.AvailableFreeSpace);
                }
                catch (Exception)
                {
                    continue;
                }

                var kind = Media(drive.Name);
                if (kind.Length > 0) label += " | " + kind;
                lines.Add("disk: " + label);
            }
        }
        catch (Exception)
        {
            // no disk lines
        }
    }

    /// <summary>
    /// Whether the drive is flash or spinning, asked of the drive itself. Windows answers with
    /// a seek-penalty flag; when the drive will not answer, the line says nothing rather than
    /// guessing.
    /// </summary>
    private static string Media(string drive)
    {
        var handle = CreateFile(@"\\.\" + drive.TrimEnd('\\'), 0, FileShare.ReadWrite, IntPtr.Zero,
            OpenExisting, 0, IntPtr.Zero);
        if (handle == IntPtr.Zero || handle == new IntPtr(-1)) return "";

        try
        {
            var query = new byte[12];
            BitConverter.GetBytes(7).CopyTo(query, 0); // StorageDeviceSeekPenaltyProperty
            var result = new byte[16];

            if (!DeviceIoControl(handle, IoctlStorageQueryProperty, query, query.Length,
                    result, result.Length, out var returned, IntPtr.Zero) || returned < 12)
            {
                return "";
            }

            // STORAGE_DEVICE_SEEK_PENALTY_DESCRIPTOR: version, size, then the flag.
            return result[9] != 0 ? "hdd" : "ssd";
        }
        catch (Exception)
        {
            return "";
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private const uint IoctlStorageQueryProperty = 0x2D1400;
    private const uint OpenExisting = 3;

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateFile(string name, uint access, FileShare share, IntPtr security,
        uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(IntPtr device, uint control, byte[] input, int inputSize,
        byte[] output, int outputSize, out int returned, IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    // ---- display -----------------------------------------------------------------

    private static void Display(List<string> lines)
    {
        try
        {
            var width = GetSystemMetrics(0);
            var height = GetSystemMetrics(1);
            if (width <= 0 || height <= 0) return;

            var dpi = Dpi();
            var scale = (int)Math.Round(dpi / 96.0 * 100);

            lines.Add("display: " + width + "x" + height + " | " + scale + "% scaling");
        }
        catch (Exception)
        {
            // no display line
        }
    }

    private static uint Dpi()
    {
        try
        {
            var dpi = GetDpiForSystem();
            return dpi == 0 ? 96u : dpi;
        }
        catch (Exception)
        {
            return 96;
        }
    }

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

    // ---- virtual machine ---------------------------------------------------------

    /// <summary>Whether this Windows is a guest, read from what the firmware says it is.</summary>
    private static void Virtual(List<string> lines)
    {
        try
        {
            using var bios = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
            var text = (Squash(bios?.GetValue("SystemManufacturer") as string ?? "") + " " +
                        Squash(bios?.GetValue("SystemProductName") as string ?? "")).Trim();

            string[] guests = { "vmware", "virtualbox", "innotek", "hyper-v", "virtual machine", "qemu", "parallels", "xen", "bochs" };
            var guest = guests.FirstOrDefault(g => text.Contains(g, StringComparison.OrdinalIgnoreCase));

            lines.Add("virtual machine: " + (guest is null ? "no" : "yes (" + guest + ")"));
        }
        catch (Exception)
        {
            // no line
        }
    }

    // ---- the app's own numbers ---------------------------------------------------

    /// <summary>
    /// The frame-time line the Hub writes when a frame misses its budget, and the last average
    /// speed Transfer logged. Both are read from the logs already gathered, so nothing extra is
    /// measured and nothing runs in the background.
    /// </summary>
    public static List<string> Performance(string hubLog, string transferLog)
    {
        var lines = new List<string>();

        var frame = Last(hubLog, "frame");
        if (frame.Length > 0) lines.Add("frame line: " + frame);

        var speed = Last(transferLog, "MB/s");
        if (speed.Length > 0) lines.Add("transfer speed: " + speed);

        return lines;
    }

    private static string Last(string text, string marker)
    {
        if (string.IsNullOrEmpty(text)) return "";

        var found = "";
        foreach (var line in text.Split('\n'))
        {
            if (line.Contains(marker, StringComparison.OrdinalIgnoreCase)) found = line.Trim();
        }

        return found.Length > 220 ? found.Substring(found.Length - 220) : found;
    }

    // ---- small helpers -----------------------------------------------------------

    private static string Gigabytes(long bytes) =>
        (bytes / 1024.0 / 1024.0 / 1024.0).ToString("0.#", CultureInfo.InvariantCulture) + " GB";

    private static string Join(string? first, string? second)
    {
        var parts = new[] { Squash(first ?? ""), Squash(second ?? "") }.Where(p => p.Length > 0);
        return string.Join(" ", parts);
    }

    private static string Squash(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        return string.Join(" ", text.Split(new[] { ' ', '\t', '\r', '\n' },
            StringSplitOptions.RemoveEmptyEntries)).Trim();
    }
}
