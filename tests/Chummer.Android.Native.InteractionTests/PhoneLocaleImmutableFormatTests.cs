using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Chummer.Android.Native;
using Microsoft.Maui.Storage;

internal static class PhoneLocaleImmutableFormatTests
{
    public static void Run()
    {
        CultureInfo oldFormats = CultureInfo.CurrentCulture, oldUi = CultureInfo.CurrentUICulture;
        CultureInfo? oldDefaultFormats = CultureInfo.DefaultThreadCurrentCulture;
        CultureInfo? oldDefaultUi = CultureInfo.DefaultThreadCurrentUICulture;
        try
        {
            var preferences = new MemoryPreferences();
            var device = (CultureInfo)CultureInfo.GetCultureInfo("de-AT").Clone();
            device.NumberFormat.NumberDecimalSeparator = ";";
            device.NumberFormat.NumberGroupSeparator = "'";
            device.DateTimeFormat.ShortDatePattern = "yyyy/MM/dd";
            string expectedNumber = 1234.56m.ToString("N2", device);
            string expectedDate = new DateTime(2026, 11, 21).ToString("d", device);
            var selection = PhoneLocalePolicy.InitializeFromPreferences(preferences,
                CultureInfo.GetCultureInfo("ja-JP"), device);
            Require(selection.UsesEnglishFallback && CultureInfo.CurrentUICulture.Name == "en-US",
                "Unsupported UI language keeps the existing English fallback.");
            CultureInfo current = CultureInfo.CurrentCulture;
            Require(current.Name == "de-AT" && !ReferenceEquals(current, device),
                "Following the phone preserves its region in an independent snapshot.");
            Require(IsImmutable(current) && IsImmutable(PhoneLocalePolicy.SystemFormatCulture)
                && IsImmutable(CultureInfo.DefaultThreadCurrentCulture!),
                "Formats and all nested culture inputs are immutable for queued Core operations.");
            Require(!device.IsReadOnly && !device.NumberFormat.IsReadOnly,
                "Initialization must not freeze or alter the caller's device culture.");
            Require(1234.56m.ToString("N2") == expectedNumber
                && new DateTime(2026, 11, 21).ToString("d") == expectedDate,
                "Custom device number and date formats survive the snapshot.");
            device.NumberFormat.NumberDecimalSeparator = ":";
            device.DateTimeFormat.ShortDatePattern = "dd.MM.yyyy";
            Require(1234.56m.ToString("N2") == expectedNumber
                && new DateTime(2026, 11, 21).ToString("d") == expectedDate,
                "Later device mutations cannot change an active operation's formats.");
            Task.Run(() => Require(IsImmutable(CultureInfo.CurrentCulture)
                && 1234.56m.ToString("N2") == expectedNumber,
                "Background work inherits the frozen device formats.")).GetAwaiter().GetResult();
            try
            {
                current.NumberFormat.NumberDecimalSeparator = ":";
                throw new Exception("Active culture mutation unexpectedly succeeded.");
            }
            catch (InvalidOperationException) { }
            PhoneLocalePolicy.SavePreferences(preferences, new("es", "en-US"));
            PhoneLocalePolicy.InitializeFromPreferences(preferences,
                CultureInfo.GetCultureInfo("ja-JP"), device);
            Require(CultureInfo.CurrentUICulture.Name == "es" && CultureInfo.CurrentCulture.Name == "en-US"
                && IsImmutable(CultureInfo.CurrentCulture) && 1234.56m.ToString("N2") == "1,234.56",
                "Explicit region and language choices remain independent and immutable.");
            Console.WriteLine("PASS immutable phone formats: custom formats, background inheritance, caller isolation, mutation refusal and explicit region.");
        }
        finally
        {
            CultureInfo.CurrentCulture = oldFormats;
            CultureInfo.CurrentUICulture = oldUi;
            CultureInfo.DefaultThreadCurrentCulture = oldDefaultFormats;
            CultureInfo.DefaultThreadCurrentUICulture = oldDefaultUi;
        }
    }

    private static bool IsImmutable(CultureInfo culture) => culture.IsReadOnly
        && culture.NumberFormat.IsReadOnly && culture.DateTimeFormat.IsReadOnly
        && culture.DateTimeFormat.Calendar.IsReadOnly;

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    internal sealed class MemoryPreferences : IPreferences
    {
        private readonly Dictionary<string, object> values = new();
        public bool ContainsKey(string key, string? sharedName = null) => values.ContainsKey(key);
        public void Remove(string key, string? sharedName = null) => values.Remove(key);
        public void Clear(string? sharedName = null) => values.Clear();
        public void Set<T>(string key, T value, string? sharedName = null) => values[key] = value!;
        public T Get<T>(string key, T defaultValue, string? sharedName = null)
            => values.TryGetValue(key, out var value) ? (T)value : defaultValue;
    }
}
