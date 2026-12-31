using System.Globalization;

namespace Awaf.Core;

public static class Formatting
{
    static readonly string[] s_units = ["KB", "MB", "GB", "TB", "PB"];

    public static string Size(long bytes)
    {
        if (bytes < 0) return "—";
        if (bytes < 1024) return bytes.ToString(CultureInfo.InvariantCulture) + " B";
        double value = bytes;
        int unit = -1;
        do
        {
            value /= 1024d;
            unit++;
        } while (value >= 1024d && unit < s_units.Length - 1);

        string format = value >= 100 ? "0" : value >= 10 ? "0.#" : "0.##";
        return value.ToString(format, CultureInfo.InvariantCulture) + " " + s_units[unit];
    }

    public static string Count(long count) => count.ToString("N0", CultureInfo.InvariantCulture);

    public static string RelativeDate(DateTime value, DateTime now)
    {
        DateTime today = now.Date;
        DateTime day = value.Date;
        int delta = (int)(today - day).TotalDays;
        if (delta == 0) return Awaf.Core.Loc.T("今天 ") + value.ToString("HH:mm", CultureInfo.InvariantCulture);
        if (delta == 1) return Awaf.Core.Loc.T("昨天 ") + value.ToString("HH:mm", CultureInfo.InvariantCulture);
        if (delta > 1 && delta < 7) return delta + Awaf.Core.Loc.T(" 天前 ") + value.ToString("HH:mm", CultureInfo.InvariantCulture);
        if (value.Year == now.Year) return value.ToString(Awaf.Core.Loc.T("M月d日 HH:mm"), CultureInfo.InvariantCulture);
        return value.ToString(Awaf.Core.Loc.T("yyyy年M月d日"), CultureInfo.InvariantCulture);
    }

    public static string FullDate(DateTime value) => value.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    public static string Duration(TimeSpan elapsed)
    {
        if (elapsed.TotalMilliseconds < 1) return Awaf.Core.Loc.T("<1 毫秒");
        if (elapsed.TotalSeconds < 1) return elapsed.TotalMilliseconds.ToString("0", CultureInfo.InvariantCulture) + Awaf.Core.Loc.T(" 毫秒");
        if (elapsed.TotalSeconds < 60) return elapsed.TotalSeconds.ToString("0.##", CultureInfo.InvariantCulture) + Awaf.Core.Loc.T(" 秒");
        return ((int)elapsed.TotalMinutes) + Awaf.Core.Loc.T(" 分 ") + elapsed.Seconds.ToString("00", CultureInfo.InvariantCulture) + Awaf.Core.Loc.T(" 秒");
    }

    public static string Elapsed(TimeSpan elapsed) => Duration(elapsed);
}
