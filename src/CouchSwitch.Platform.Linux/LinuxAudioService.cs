using System.Text.RegularExpressions;
using CouchSwitch.Models;

namespace CouchSwitch.Platform.Linux;

public class LinuxAudioService : IAudioService
{
    private const string CardProfilePrefix = "CARD_PROFILE::";

    private sealed record CardProfileCandidate(string CardName, string ProfileName, string Description, bool Available, bool IsActive);

    public List<AudioEndpointItem> GetPlaybackDevices(bool includeStandby = true)
    {
        var list = new List<AudioEndpointItem>();
        if (!LinuxProcessHelper.CommandExists("pactl")) return list;

        string defaultSink = GetDefaultSinkName();
        var activeSinks = QueryActiveSinks(defaultSink);
        list.AddRange(activeSinks);

        if (includeStandby)
        {
            var cards = QueryHdmiCardProfiles();
            foreach (var cp in cards)
            {
                if (cp.IsActive) continue;
                bool alreadyRepresented = activeSinks.Any(s =>
                    s.Id.Contains("hdmi", StringComparison.OrdinalIgnoreCase) &&
                    s.Name.Contains(cp.Description, StringComparison.OrdinalIgnoreCase));

                if (!alreadyRepresented && cp.Available)
                {
                    list.Add(new AudioEndpointItem(
                        Id: $"{CardProfilePrefix}{cp.CardName}::{cp.ProfileName}",
                        Name: cp.Description,
                        IsDefault: false,
                        IsStandby: true));
                }
            }
        }

        return list
            .OrderBy(d => d.IsStandby)
            .ThenByDescending(d => d.IsDefault)
            .ThenBy(d => d.Name)
            .ToList();
    }

    public (bool Success, string ChosenName) SetDefaultPlaybackDevice(
        string? targetId,
        string? fallbackNameMatch,
        string? tvDisplayNameHint = null,
        string? avoidDeskAudioId = null)
    {
        if (!LinuxProcessHelper.CommandExists("pactl"))
            return (false, "");

        try
        {
            // Activate explicit PipeWire/PulseAudio card profile if saved as a standby HDMI profile
            if (!string.IsNullOrWhiteSpace(targetId) && targetId.StartsWith(CardProfilePrefix, StringComparison.Ordinal))
            {
                var parts = targetId[CardProfilePrefix.Length..].Split("::", 2);
                if (parts.Length == 2)
                {
                    LinuxProcessHelper.Run("pactl", new[] { "set-card-profile", parts[0], parts[1] }, 4000);
                    Thread.Sleep(450);
                    targetId = AudioEndpointItem.AutoTvHdmiId;
                }
            }

            string defaultSink = GetDefaultSinkName();
            var activeSinks = QueryActiveSinks(defaultSink);

            bool wantsAutoTv = string.IsNullOrWhiteSpace(targetId) ||
                               string.Equals(targetId, AudioEndpointItem.AutoTvHdmiId, StringComparison.OrdinalIgnoreCase);

            bool accidentallySameAsDesk = !string.IsNullOrWhiteSpace(avoidDeskAudioId) &&
                                          string.Equals(targetId, avoidDeskAudioId, StringComparison.OrdinalIgnoreCase);

            AudioEndpointItem? match = null;

            if (!wantsAutoTv && !accidentallySameAsDesk)
            {
                match = activeSinks.FirstOrDefault(s => string.Equals(s.Id, targetId, StringComparison.OrdinalIgnoreCase))
                        ?? activeSinks.FirstOrDefault(s => !string.IsNullOrWhiteSpace(fallbackNameMatch) &&
                                                           s.Name.Contains(fallbackNameMatch, StringComparison.OrdinalIgnoreCase));
            }

            if (match == null && (wantsAutoTv || accidentallySameAsDesk || !string.IsNullOrWhiteSpace(tvDisplayNameHint)))
            {
                if (!string.IsNullOrWhiteSpace(tvDisplayNameHint))
                {
                    match = activeSinks.FirstOrDefault(s =>
                        !string.Equals(s.Id, avoidDeskAudioId, StringComparison.OrdinalIgnoreCase) &&
                        s.Name.Contains(tvDisplayNameHint, StringComparison.OrdinalIgnoreCase));
                }

                match ??= activeSinks.FirstOrDefault(s =>
                    !string.Equals(s.Id, avoidDeskAudioId, StringComparison.OrdinalIgnoreCase) &&
                    (s.Id.Contains("hdmi", StringComparison.OrdinalIgnoreCase) ||
                     s.Name.Contains("HDMI", StringComparison.OrdinalIgnoreCase) ||
                     s.Name.Contains("TV", StringComparison.OrdinalIgnoreCase)));

                // If no active HDMI sink exists yet, check PipeWire cards for an available HDMI profile and activate it
                if (match == null)
                {
                    var availableHdmiProfile = QueryHdmiCardProfiles()
                        .FirstOrDefault(p => p.Available && p.ProfileName.Contains("hdmi-stereo", StringComparison.OrdinalIgnoreCase))
                        ?? QueryHdmiCardProfiles().FirstOrDefault(p => p.Available);

                    if (availableHdmiProfile != null)
                    {
                        LinuxProcessHelper.Run("pactl", new[] { "set-card-profile", availableHdmiProfile.CardName, availableHdmiProfile.ProfileName }, 4000);
                        Thread.Sleep(500);
                        activeSinks = QueryActiveSinks(GetDefaultSinkName());
                        match = activeSinks.FirstOrDefault(s =>
                            !string.Equals(s.Id, avoidDeskAudioId, StringComparison.OrdinalIgnoreCase) &&
                            (s.Id.Contains("hdmi", StringComparison.OrdinalIgnoreCase) ||
                             s.Name.Contains("HDMI", StringComparison.OrdinalIgnoreCase)));
                    }
                }
            }

            if (match == null && !string.IsNullOrWhiteSpace(targetId))
            {
                match = activeSinks.FirstOrDefault(s => string.Equals(s.Id, targetId, StringComparison.OrdinalIgnoreCase));
            }

            if (match == null) return (false, "");

            var (rc, _, _) = LinuxProcessHelper.Run("pactl", new[] { "set-default-sink", match.Id }, 4000);
            if (rc != 0) return (false, "");

            // Move any currently playing audio streams to the new sink
            MoveActiveStreamsToSink(match.Id);
            return (true, match.Name);
        }
        catch
        {
            return (false, "");
        }
    }

    private static string GetDefaultSinkName()
    {
        var (rc, stdOut, _) = LinuxProcessHelper.Run("pactl", new[] { "get-default-sink" }, 3000);
        return rc == 0 ? stdOut.Trim() : "";
    }

    private static List<AudioEndpointItem> QueryActiveSinks(string defaultSink)
    {
        var list = new List<AudioEndpointItem>();
        var (rc, stdOut, _) = LinuxProcessHelper.Run("pactl", new[] { "list", "sinks" }, 4000);
        if (rc != 0 || string.IsNullOrWhiteSpace(stdOut)) return list;

        string? curName = null;
        string? curDesc = null;

        void Flush()
        {
            if (string.IsNullOrWhiteSpace(curName)) return;
            string desc = string.IsNullOrWhiteSpace(curDesc) ? curName : curDesc;
            bool isDef = string.Equals(curName, defaultSink, StringComparison.OrdinalIgnoreCase);
            list.Add(new AudioEndpointItem(curName, desc, isDef, IsStandby: false));
        }

        foreach (string rawLine in stdOut.Split('\n'))
        {
            string line = rawLine.Trim();
            if (line.StartsWith("Sink #", StringComparison.Ordinal))
            {
                Flush();
                curName = null;
                curDesc = null;
            }
            else if (line.StartsWith("Name:", StringComparison.Ordinal))
            {
                curName = line["Name:".Length..].Trim();
            }
            else if (line.StartsWith("Description:", StringComparison.Ordinal))
            {
                curDesc = line["Description:".Length..].Trim();
            }
        }
        Flush();

        return list;
    }

    private static List<CardProfileCandidate> QueryHdmiCardProfiles()
    {
        var results = new List<CardProfileCandidate>();
        var (rc, stdOut, _) = LinuxProcessHelper.Run("pactl", new[] { "list", "cards" }, 4000);
        if (rc != 0 || string.IsNullOrWhiteSpace(stdOut)) return results;

        string cardName = "";
        string activeProfile = "";
        bool inProfiles = false;
        var cardProfiles = new List<(string Profile, string Desc, bool Available)>();

        void FlushCard()
        {
            if (string.IsNullOrWhiteSpace(cardName)) return;
            foreach (var p in cardProfiles)
            {
                results.Add(new CardProfileCandidate(
                    cardName,
                    p.Profile,
                    p.Desc,
                    p.Available,
                    string.Equals(p.Profile, activeProfile, StringComparison.Ordinal)));
            }
        }

        foreach (string rawLine in stdOut.Split('\n'))
        {
            string trimmed = rawLine.Trim();
            if (trimmed.StartsWith("Card #", StringComparison.Ordinal))
            {
                FlushCard();
                cardName = "";
                activeProfile = "";
                inProfiles = false;
                cardProfiles.Clear();
            }
            else if (trimmed.StartsWith("Name:", StringComparison.Ordinal) && string.IsNullOrEmpty(cardName))
            {
                cardName = trimmed["Name:".Length..].Trim();
            }
            else if (trimmed == "Profiles:")
            {
                inProfiles = true;
            }
            else if (trimmed.StartsWith("Active Profile:", StringComparison.Ordinal))
            {
                inProfiles = false;
                activeProfile = trimmed["Active Profile:".Length..].Trim();
            }
            else if (inProfiles && trimmed.StartsWith("output:hdmi-stereo", StringComparison.OrdinalIgnoreCase))
            {
                var m = Regex.Match(trimmed, @"^(output:[^\s:]+):\s*(.+?)\s*\(.*available:\s*(yes|no|unknown)\)");
                if (m.Success)
                {
                    string prof = m.Groups[1].Value;
                    string desc = m.Groups[2].Value.Trim();
                    bool avail = string.Equals(m.Groups[3].Value, "yes", StringComparison.OrdinalIgnoreCase);
                    cardProfiles.Add((prof, desc, avail));
                }
            }
        }
        FlushCard();

        return results;
    }

    private static void MoveActiveStreamsToSink(string sinkName)
    {
        var (rc, stdOut, _) = LinuxProcessHelper.Run("pactl", new[] { "list", "short", "sink-inputs" }, 3000);
        if (rc != 0 || string.IsNullOrWhiteSpace(stdOut)) return;

        foreach (string line in stdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var cols = line.Split('\t', StringSplitOptions.RemoveEmptyEntries);
            if (cols.Length > 0 && int.TryParse(cols[0].Trim(), out int inputId))
            {
                LinuxProcessHelper.Run("pactl", new[] { "move-sink-input", inputId.ToString(), sinkName }, 2000);
            }
        }
    }
}
