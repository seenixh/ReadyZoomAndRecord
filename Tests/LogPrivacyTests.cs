using Xunit;

namespace ReadyZoom.Tests;

/// <summary>
/// The log must keep no personal details: what's masked, and what must stay as it is (times, versions, sizes, error
/// codes), so a report still says what happened. Addresses and names here are examples.
/// </summary>
public class LogPrivacyTests
{
    // ------------------------------------------------------------------ masked

    [Theory]
    [InlineData("Update check: the proxy at 192.168.0.25.", "192.168.0.25")]                     // end of a sentence
    [InlineData("Connected from ::ffff:10.0.0.42 for the update", "10.0.0.42")]                  // IPv4 over IPv6
    [InlineData("Screen share to 172.16.5.9 stopped", "172.16.5.9")]
    [InlineData("Connecting to [2001:db8::8a2e:370:7334]:443", "2001:db8::8a2e")]                 // IPv6 in brackets
    [InlineData("Listening on fe80::1c2b:3a4d:5e6f:7a8b%12 now", "fe80::1c2b")]                  // IPv6, no brackets
    [InlineData("From 2001:db8:85a3:0:0:8a2e:370:7334, a request", "2001:db8:85a3")]             // all eight groups
    public void Masks_ip_addresses(string line, string secret)
    {
        var masked = LogPrivacy.Scrub(line);
        Assert.DoesNotContain(secret, masked);
        Assert.Contains(LogPrivacy.IpMark, masked);
    }

    [Fact]
    public void Masks_email_addresses() =>
        Assert.Equal("Signed in as <email>.", LogPrivacy.Scrub("Signed in as someone@example.com."));

    [Theory]
    [InlineData(@"Saved C:\Users\SomeoneElse\Videos\Recording 2026-12-14.mp4",
                @"Saved C:\Users\<user>\Videos\Recording 2026-12-14.mp4")]
    [InlineData("Opened file:///C:/Users/SomeoneElse/Pictures/shot.png", "Opened file:///C:/Users/<user>/Pictures/shot.png")]
    [InlineData(@"C:\Users\Public\Videos stays", @"C:\Users\Public\Videos stays")]
    public void Masks_other_home_folders(string line, string expected) =>
        Assert.Equal(expected, LogPrivacy.Scrub(line));

    [Fact]
    public void Masks_this_users_home_folder_and_name()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var masked = LogPrivacy.Scrub($@"Recordings: {home}\Videos\Ready Zoom (user {Environment.UserName})");
        Assert.StartsWith(@"Recordings: %USERPROFILE%\Videos\Ready Zoom", masked);
        if (Environment.UserName.Length >= 3) Assert.DoesNotContain(Environment.UserName, masked, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Masks_this_pcs_name()
    {
        if (Environment.MachineName.Length < 3) return;
        var masked = LogPrivacy.Scrub($@"Saving to \\{Environment.MachineName}\Videos");
        Assert.DoesNotContain(Environment.MachineName, masked, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("Weather: https://api.open-meteo.com/v1/forecast?latitude=40.71&longitude=-74.01")]
    [InlineData("Place found at 40.7128, -74.0060")]
    public void Masks_locations(string line)
    {
        var masked = LogPrivacy.Scrub(line);
        Assert.DoesNotContain("40.71", masked);
        Assert.DoesNotContain("74.01", masked);
    }

    // ------------------------------------------------------------------ kept as they are

    [Theory]
    [InlineData("Started: Ready Zoom and Record 1.8.0 on Windows 11 Pro 10.0.26300")]
    [InlineData("Loaded System.Private.CoreLib, Version=10.0.0.0, Culture=neutral")]
    [InlineData("Recording started at 10:51:34, stopped at 4:31:30 AM.")]
    [InlineData("Capture 2560x1440 at 60 fps, zoom 2x")]
    [InlineData("Update: https://github.com/releases/latest")]
    [InlineData("Local: http://127.0.0.1:8080/ and http://localhost:8080/")]
    [InlineData("Listening on [::1]:8080 and ::1")]
    [InlineData("std::chrono::steady_clock failed with 0x80004005")]
    [InlineData("Saved Recording 2026-12-14 10-51-34.mp4 (512.5 MB)")]
    [InlineData("Outline color: The parameter is incorrect.")]
    public void Keeps_what_isnt_personal(string line) =>
        Assert.Equal(line, LogPrivacy.Scrub(line));

    [Fact]
    public void Never_throws_or_loses_an_empty_line()
    {
        Assert.Equal("", LogPrivacy.Scrub(""));
        Assert.Equal("   ", LogPrivacy.Scrub("   "));
    }
}
