using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace EDetection.Desktop.Models;

// A hand-edited settings file must not send the whole settings page back to
// defaults just because the new optional members have the wrong shape.  The
// converters skip malformed elements while preserving every valid entry.
public sealed class TolerantPushChannelListConverter : JsonConverter<List<PushChannelSettings>?>
{
    public override List<PushChannelSettings>? Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            reader.Read();
            return null;
        }

        if (reader.TokenType != JsonTokenType.StartArray)
        {
            reader.Skip();
            return [];
        }

        var channels = new List<PushChannelSettings>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType != JsonTokenType.StartObject)
            {
                reader.Skip();
                continue;
            }

            try
            {
                using var document = JsonDocument.ParseValue(ref reader);
                var channel = document.RootElement.Deserialize<PushChannelSettings>(options);
                if (channel is not null)
                {
                    channels.Add(channel);
                }
            }
            catch (JsonException)
            {
                // The element was already consumed by ParseValue; skip it.
            }
        }

        return channels;
    }

    public override void Write(
        Utf8JsonWriter writer,
        List<PushChannelSettings>? value,
        JsonSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNullValue();
            return;
        }

        writer.WriteStartArray();
        foreach (var channel in value)
        {
            JsonSerializer.Serialize(writer, channel, options);
        }

        writer.WriteEndArray();
    }
}

public sealed class TolerantPushPolicyConverter : JsonConverter<string>
{
    public override string Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            return reader.GetString() ?? "";
        }

        reader.Skip();
        return "";
    }

    public override void Write(
        Utf8JsonWriter writer,
        string value,
        JsonSerializerOptions options) =>
        writer.WriteStringValue(value);
}

// A push channel has one secret.  The slot exists so credential resources can
// grow a second secret later without changing the settings schema or the
// credential-store contract; today only Primary is defined.
public enum PushCredentialSlot
{
    Primary = 0,
}

public static class PushChannelProviders
{
    public const string Ntfy = "ntfy";

    public const string Bark = "bark";

    public static bool IsSupported(string? provider) =>
        string.Equals(provider, Ntfy, StringComparison.OrdinalIgnoreCase)
        || string.Equals(provider, Bark, StringComparison.OrdinalIgnoreCase);

    public static string Normalize(string? provider) =>
        string.Equals(provider, Bark, StringComparison.OrdinalIgnoreCase)
            ? Bark
            : string.Equals(provider, Ntfy, StringComparison.OrdinalIgnoreCase)
                ? Ntfy
                : (provider ?? "").Trim();
}

/// <summary>
/// Persisted description of one remote push target.  Secrets never live here;
/// the credential slot only identifies which vault entry belongs to the
/// channel.
/// </summary>
public sealed class PushChannelSettings
{
    public string Id { get; set; } = "";

    public string Provider { get; set; } = "";

    public string Name { get; set; } = "";

    public bool Enabled { get; set; } = true;

    public string ServerUrl { get; set; } = "";

    public string Topic { get; set; } = "";

    public int PriorityIndex { get; set; } = 2;

    public string Group { get; set; } = "";

    public int CredentialSlot { get; set; }

    public PushChannelSettings Copy() => new()
    {
        Id = Id,
        Provider = Provider,
        Name = Name,
        Enabled = Enabled,
        ServerUrl = ServerUrl,
        Topic = Topic,
        PriorityIndex = PriorityIndex,
        Group = Group,
        CredentialSlot = CredentialSlot,
    };
}

/// <summary>
/// Policy names, validation and normalization shared by settings loading,
/// persistence and the dispatcher.  SettingsVersion stays at 10; the new
/// members are additive and are normalized without resetting the whole file.
/// </summary>
public static class PushChannelPolicy
{
    public const string All = "all";

    public const string StopOnSuccess = "stopOnSuccess";

    public const string StopOnFailure = "stopOnFailure";

    public const int MaxChannels = 12;

    public const int MaxNameLength = 80;

    public const int MaxServerUrlLength = 2048;

    public const int MaxGroupLength = 128;

    public const int NtfyMaxTopicLength = 64;

    private static readonly Regex NtfyTopicPattern = new(
        $"^[A-Za-z0-9_-]{{1,{NtfyMaxTopicLength}}}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static string NormalizePolicy(string? policy)
    {
        var trimmed = policy?.Trim();
        if (string.Equals(trimmed, StopOnSuccess, StringComparison.OrdinalIgnoreCase))
        {
            return StopOnSuccess;
        }

        if (string.Equals(trimmed, StopOnFailure, StringComparison.OrdinalIgnoreCase))
        {
            return StopOnFailure;
        }

        return All;
    }

    public static int ToPolicyIndex(string? policy) => NormalizePolicy(policy) switch
    {
        StopOnSuccess => 1,
        StopOnFailure => 2,
        _ => 0,
    };

    public static string FromPolicyIndex(int index) => Math.Clamp(index, 0, 2) switch
    {
        1 => StopOnSuccess,
        2 => StopOnFailure,
        _ => All,
    };

    public static string DescribePolicy(int index) => Math.Clamp(index, 0, 2) switch
    {
        1 => "按列表顺序发送，成功后立即停止；失败或配置不完整的渠道会继续尝试下一个。",
        2 => "按列表顺序发送，遇到失败或配置不完整时立即停止；后续渠道标记为未尝试。",
        _ => "并发发送到所有已启用渠道；单个渠道失败不会影响其他渠道。",
    };

    public static bool IsValidNtfyTopic(string? topic) =>
        !string.IsNullOrWhiteSpace(topic) && NtfyTopicPattern.IsMatch(topic.Trim());

    public static string GetDefaultServerUrl(string? provider) =>
        string.Equals(provider, PushChannelProviders.Bark, StringComparison.OrdinalIgnoreCase)
            ? "https://api.day.app"
            : "https://ntfy.sh";

    public static string GetDefaultName(string? provider) =>
        string.Equals(provider, PushChannelProviders.Bark, StringComparison.OrdinalIgnoreCase)
            ? "Bark"
            : string.Equals(provider, PushChannelProviders.Ntfy, StringComparison.OrdinalIgnoreCase)
                ? "ntfy"
                : "推送渠道";

    /// <summary>
    /// Drops structurally invalid entries, caps the list, disables unknown
    /// providers instead of deleting them and keeps every value the dispatcher
    /// and editor need to recover.  An explicit empty list stays empty.
    /// </summary>
    public static List<PushChannelSettings> Sanitize(
        IEnumerable<PushChannelSettings>? channels,
        out bool changed)
    {
        changed = false;
        var result = new List<PushChannelSettings>();
        var ids = new HashSet<string>(StringComparer.Ordinal);

        foreach (var channel in channels ?? [])
        {
            if (channel is null)
            {
                changed = true;
                continue;
            }

            var id = (channel.Id ?? "").Trim();
            var provider = (channel.Provider ?? "").Trim();
            if (id.Length == 0 || provider.Length == 0)
            {
                changed = true;
                continue;
            }

            if (result.Count >= MaxChannels || !ids.Add(id))
            {
                changed = true;
                continue;
            }

            var supported = PushChannelProviders.IsSupported(provider);
            var normalizedProvider = supported
                ? PushChannelProviders.Normalize(provider)
                : provider;

            var topic = (channel.Topic ?? "").Trim();
            // A non-empty invalid ntfy topic cannot ever deliver.  Skip the
            // entry instead of silently forwarding to ntfy's validation error.
            if (normalizedProvider == PushChannelProviders.Ntfy
                && topic.Length > 0
                && !IsValidNtfyTopic(topic))
            {
                ids.Remove(id);
                changed = true;
                continue;
            }

            var name = (channel.Name ?? "").Trim();
            if (name.Length == 0)
            {
                name = GetDefaultName(normalizedProvider);
            }

            if (name.Length > MaxNameLength)
            {
                name = name[..MaxNameLength];
            }

            var serverUrl = (channel.ServerUrl ?? "").Trim();
            if (serverUrl.Length > MaxServerUrlLength)
            {
                serverUrl = serverUrl[..MaxServerUrlLength];
            }

            var group = (channel.Group ?? "").Trim();
            if (group.Length > MaxGroupLength)
            {
                group = group[..MaxGroupLength];
            }

            var enabled = supported && channel.Enabled;
            if (!supported && channel.Enabled)
            {
                // Unknown providers are preserved but never dispatched.
                changed = true;
            }

            var sanitized = new PushChannelSettings
            {
                Id = id,
                Provider = normalizedProvider,
                Name = name,
                Enabled = enabled,
                ServerUrl = serverUrl,
                Topic = topic,
                PriorityIndex = Math.Clamp(channel.PriorityIndex, 0, 4),
                Group = group,
                CredentialSlot = (int)PushCredentialSlot.Primary,
            };

            if (!AreEqual(channel, sanitized))
            {
                changed = true;
            }

            result.Add(sanitized);
        }

        if (channels is not null)
        {
            var originalCount = channels.Count();
            if (originalCount != result.Count)
            {
                changed = true;
            }
        }

        return result;
    }

    public static bool AreEqual(PushChannelSettings? left, PushChannelSettings? right)
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        if (left is null || right is null)
        {
            return false;
        }

        return string.Equals(left.Id, right.Id, StringComparison.Ordinal)
            && string.Equals(left.Provider, right.Provider, StringComparison.Ordinal)
            && string.Equals(left.Name, right.Name, StringComparison.Ordinal)
            && left.Enabled == right.Enabled
            && string.Equals(left.ServerUrl, right.ServerUrl, StringComparison.Ordinal)
            && string.Equals(left.Topic, right.Topic, StringComparison.Ordinal)
            && left.PriorityIndex == right.PriorityIndex
            && string.Equals(left.Group, right.Group, StringComparison.Ordinal)
            && left.CredentialSlot == right.CredentialSlot;
    }

    public static bool AreEqual(
        IReadOnlyList<PushChannelSettings>? left,
        IReadOnlyList<PushChannelSettings>? right)
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        if (left is null || right is null || left.Count != right.Count)
        {
            return false;
        }

        for (var index = 0; index < left.Count; index++)
        {
            if (!AreEqual(left[index], right[index]))
            {
                return false;
            }
        }

        return true;
    }
}
