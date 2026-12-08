using System.Collections;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TFDeck.Deck;

namespace TFDeck.Session;

/// <summary>규격의 JSON 과 메시지 사이를 바꾼다. 필드 이름은 snake_case 다.</summary>
public static class Codec
{
    /// <summary>layout 의 해시. 같은 layout 이면 같은 값이라 덱이 이미 가진 layout 을 다시 보내지 않는다.</summary>
    public static string Hash(Layout layout) =>
        Convert.ToHexStringLower(SHA256.HashData(Encode(new Outgoing.LayoutMessage(layout, "")))[..8]);

    internal static byte[] Encode(Outgoing message)
    {
        // 객체 하나를 만들고 끝나는 짧은 일이라 사전으로 충분하다. 값이 null 이면 JSON 의 null 이다.
        Dictionary<string, object?> o = message switch
        {
            Outgoing.Hello m => new()
            {
                ["type"] = "hello", ["protocol"] = Protocol.Version, ["host_id"] = m.HostId, ["host_name"] = m.HostName,
                ["nonce"] = Convert.ToBase64String(m.Nonce),
            },
            Outgoing.Auth m => new() { ["type"] = "auth", ["mac"] = Convert.ToBase64String(m.Mac) },
            Outgoing.PairBegin m => new() { ["type"] = "pair_begin", ["commitment"] = Convert.ToBase64String(m.Commitment) },
            Outgoing.PairReveal m => new()
            {
                ["type"] = "pair_reveal", ["public_key"] = Convert.ToBase64String(m.PublicKey), ["nonce"] = Convert.ToBase64String(m.Nonce),
            },
            Outgoing.PairConfirm => new() { ["type"] = "pair_confirm" },
            Outgoing.LayoutMessage m => With(LayoutObject(m.Layout), ("type", "layout"), ("hash", m.Hash)),
            Outgoing.Asset m => new() { ["type"] = "asset", ["hash"] = m.Hash, ["data"] = Convert.ToBase64String(m.Data) },
            Outgoing.UpdateMessage m => UpdateObject(m.Update),
            Outgoing.MediaMessage m => new() { ["type"] = "media", ["session"] = m.Media is null ? null : MediaObject(m.Media) },
            Outgoing.StatsMessage m => new() { ["type"] = "stats", ["items"] = m.Items.Select(StatObject).ToList() },
            Outgoing.Chunk m => new()
            {
                ["type"] = "chunk", ["hash"] = m.Hash, ["offset"] = m.Offset, ["data"] = Convert.ToBase64String(m.Data),
            },
            Outgoing.EditResult m => m.Reason is null
                ? new() { ["type"] = "edit_result", ["accepted"] = m.Accepted }
                : new() { ["type"] = "edit_result", ["accepted"] = m.Accepted, ["reason"] = m.Reason },
            Outgoing.Mirror m => MirrorObject(m.Message),
            Outgoing.Power m => new() { ["type"] = "power", ["screen_on"] = m.ScreenOn },
            Outgoing.AppUpdate m => new()
            {
                ["type"] = "app_update", ["version"] = m.App.Version, ["hash"] = m.App.Hash, ["size"] = m.App.Size,
            },
            Outgoing.Ping => new() { ["type"] = "ping" },
            Outgoing.Error m => new() { ["type"] = "error", ["code"] = m.Code, ["message"] = m.Message },
            _ => throw new ArgumentOutOfRangeException(nameof(message)),
        };
        // 같은 내용이면 같은 바이트가 나오게 한다. layout 해시가 이것에 기댄다.
        return Json.Write(o);
    }

    /// <summary>덱의 메시지를 읽는다. 모르는 type 이면 null 이다.</summary>
    internal static Incoming? Decode(byte[] data)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(data);
        }
        catch (JsonException)
        {
            throw Bad("JSON 객체가 아니다");
        }
        using (document)
        {
            var o = document.RootElement;
            if (o.ValueKind != JsonValueKind.Object) throw Bad("JSON 객체가 아니다");
            switch (o.String("type"))
            {
                case "hello":
                {
                    var version = o.Int("protocol");
                    // 앞자리가 다른 덱은 바꾸지 않기로 한 필드만 읽는다. 화면과 테마는 쓰지 않으므로 비워 둔다.
                    var other = version != Protocol.Version;
                    var themes = other ? [] : o.Array("themes").Select(t =>
                    {
                        if (t.ValueKind != JsonValueKind.Object) throw Bad("themes 의 항목이 객체가 아니다");
                        return new Theme(t.String("id"), t.String("name"));
                    }).ToValueList();
                    return new Incoming.Hello(new DeviceHello(
                        ProtocolVersion: version,
                        DeviceId: o.String("device_id"),
                        Nonce: o.Bytes("nonce"),
                        Screen: other ? new Screen(0, 0, 0) : ReadScreen(o.Object("screen")),
                        Themes: themes,
                        PairedHostId: o.OptionalString("paired_host_id"),
                        LayoutHash: o.OptionalString("layout_hash"),
                        AppVersion: o.OptionalString("app_version")));
                }
                case "auth":
                    return new Incoming.Auth(o.Bytes("mac"));
                case "pair_public":
                    return new Incoming.PairPublic(o.Bytes("public_key"));
                case "pair_result":
                    return new Incoming.PairResult(o.Bool("accepted"));
                case "need_assets":
                    var hashes = o.Array("hashes").ToList();
                    if (hashes.Any(h => h.ValueKind != JsonValueKind.String)) throw Bad("hashes 는 문자열 목록이다");
                    return new Incoming.NeedAssets(hashes.Select(h => h.GetString()!).ToValueList());
                case "need_chunk":
                    return new Incoming.NeedChunk(o.String("hash"), o.Int("offset"));
                case "press":
                    return new Incoming.Press(o.String("id"));
                case "editing":
                    return new Incoming.Editing(o.Bool("active"));
                case "edit":
                    var pages = o.Array("pages").Select(page =>
                    {
                        if (page.ValueKind != JsonValueKind.Object) throw Bad("pages 의 항목이 객체가 아니다");
                        return page.Array("keys").Select(k =>
                        {
                            if (k.ValueKind != JsonValueKind.Object) throw Bad("keys 의 항목이 객체가 아니다");
                            return new Placement(k.String("id"), k.Int("x"), k.Int("y"), k.Int("w"), k.Int("h"));
                        }).ToValueList();
                    }).ToValueList();
                    return new Incoming.Edit(o.String("base"), pages);
                case "rotate":
                {
                    var rotation = o.Int("rotation");
                    if (rotation is not (0 or 90 or 180 or 270)) throw Bad("rotation 은 0, 90, 180, 270 중 하나다");
                    return new Incoming.Rotate(rotation);
                }
                case "volume":
                    return new Incoming.Volume(Math.Clamp(o.Double("level"), 0, 1));
                case "mirror_sources":
                    return new Incoming.Mirror(new MirrorRequest.Sources());
                case "mirror_start":
                    return new Incoming.Mirror(new MirrorRequest.Start(o.Int("stream"), o.String("source"), o.Int("max_px")));
                case "mirror_ack":
                    return new Incoming.Mirror(new MirrorRequest.Ack(o.Int("stream"), o.Int("seq")));
                case "mirror_stop":
                    return new Incoming.Mirror(new MirrorRequest.Stop(o.Int("stream")));
                case "app_update_status":
                    // 모르는 state 는 무시한다
                    return o.String("state") switch
                    {
                        "installing" => new Incoming.AppUpdateStatus(new UpdateProgress.Installing()),
                        "failed" => new Incoming.AppUpdateStatus(new UpdateProgress.Failed(o.OptionalString("message") ?? "")),
                        _ => null,
                    };
                case "pong":
                    return new Incoming.Pong();
                case "error":
                    return new Incoming.Error(o.String("code"), o.OptionalString("message") ?? "");
                default:
                    return null;
            }
        }
    }

    private static Screen ReadScreen(JsonElement s) => new(s.Int("width_px"), s.Int("height_px"), s.Double("density"));

    private static Dictionary<string, object?> LayoutObject(Layout layout)
    {
        var o = new Dictionary<string, object?>
        {
            ["rotation"] = layout.Rotation,
            ["columns"] = layout.Columns,
            ["rows"] = layout.Rows,
            ["pages"] = layout.Pages.Select(keys => new Dictionary<string, object?>
            {
                ["keys"] = keys.Select(key =>
                {
                    var k = With(Fields(key.Appearance), ("id", key.Id), ("x", key.X), ("y", key.Y), ("w", key.W), ("h", key.H));
                    if (key.Media) k["kind"] = "media";
                    if (key.Buttons is { } buttons && buttons != MediaButtons.Large) k["buttons"] = buttons.ToString().ToLowerInvariant();
                    if (key.System) k["kind"] = "system";
                    if (key.Volume) k["kind"] = "volume";
                    return k;
                }).ToList(),
            }).ToList(),
        };
        if (layout.Theme is { } theme) o["theme"] = theme;
        if (layout.Idle is { } idle)
        {
            o["idle"] = new Dictionary<string, object?>
            {
                ["after_s"] = idle.AfterS,
                ["file"] = idle.File is { } file
                    ? new Dictionary<string, object?> { ["hash"] = file.Hash, ["kind"] = Kind(file.Kind), ["size"] = file.Size }
                    : null,
            };
        }
        return o;
    }

    private static Dictionary<string, object?> UpdateObject(Update update)
    {
        var o = Fields(update.Set);
        foreach (var field in update.Reset) o[field.ToString().ToLowerInvariant()] = null;
        return With(o, ("type", "update"), ("id", update.Id));
    }

    /// <summary>들어 있는 모양 값만</summary>
    private static Dictionary<string, object?> Fields(Appearance a)
    {
        var o = new Dictionary<string, object?>();
        if (a.Icon is { } icon) o["icon"] = icon;
        if (a.Tint is { } tint) o["tint"] = tint;
        if (a.Label is { } label) o["label"] = label;
        if (a.Value is { } value) o["value"] = value;
        if (a.On is { } on) o["on"] = on;
        if (a.Level is { } level) o["level"] = level;
        return o;
    }

    private static Dictionary<string, object?> MediaObject(MediaInfo m)
    {
        var o = new Dictionary<string, object?> { ["playing"] = m.Playing };
        if (m.App is { } app) o["app"] = app;
        if (m.Title is { } title) o["title"] = title;
        if (m.Artist is { } artist) o["artist"] = artist;
        if (m.Art is { } art) o["art"] = art;
        if (m.PositionMs is { } position) o["position_ms"] = position;
        if (m.DurationMs is { } duration) o["duration_ms"] = duration;
        return o;
    }

    private static Dictionary<string, object?> StatObject(Stat s)
    {
        var o = new Dictionary<string, object?> { ["id"] = s.Id, ["label"] = s.Label, ["value"] = s.Value };
        if (s.Level is { } level) o["level"] = level;
        return o;
    }

    private static Dictionary<string, object?> MirrorObject(MirrorMessage message) => message switch
    {
        MirrorMessage.Sources m => new()
        {
            ["type"] = "mirror_sources",
            ["allowed"] = m.Allowed,
            ["sources"] = m.List.Select(source =>
            {
                var o = new Dictionary<string, object?>
                {
                    ["id"] = source.Id,
                    ["kind"] = source.Kind == MirrorSourceKind.Display ? "display" : "window",
                    ["name"] = source.Name,
                    ["width"] = source.Width,
                    ["height"] = source.Height,
                };
                if (source.App is { } app) o["app"] = app;
                if (source.Icon is { } icon) o["icon"] = icon;
                if (source.Thumb is { } thumb) o["thumb"] = Convert.ToBase64String(thumb);
                return o;
            }).ToList(),
        },
        MirrorMessage.Playing m => new()
        {
            ["type"] = "mirror_state", ["stream"] = m.Stream, ["state"] = "playing", ["width"] = m.Width, ["height"] = m.Height,
        },
        MirrorMessage.Denied m => new() { ["type"] = "mirror_state", ["stream"] = m.Stream, ["state"] = "denied" },
        MirrorMessage.Ended m => new() { ["type"] = "mirror_state", ["stream"] = m.Stream, ["state"] = "ended" },
        MirrorMessage.Frame m => new()
        {
            ["type"] = "mirror_frame", ["stream"] = m.Stream, ["seq"] = m.Seq, ["key"] = m.Key, ["data"] = Convert.ToBase64String(m.Data),
        },
        _ => throw new ArgumentOutOfRangeException(nameof(message)),
    };

    private static string Kind(IdleKind kind) => kind == IdleKind.Video ? "video" : "image";

    private static Dictionary<string, object?> With(Dictionary<string, object?> o, params (string Key, object? Value)[] values)
    {
        foreach (var (key, value) in values) o[key] = value;
        return o;
    }

    private static SessionException Bad(string detail) => new(SessionError.BadMessage, detail);

    // 덱의 메시지를 엄격하게 읽는다. 정수는 소수점 아래가 없는 수여야 하고(참거짓이 아니라), 참거짓은 JSON 의 true/false 여야 한다.

    private static JsonElement Need(this JsonElement o, string name, params JsonValueKind[] kinds)
    {
        if (!o.TryGetProperty(name, out var v) || !kinds.Contains(v.ValueKind)) throw Bad($"{name} 가 없거나 형식이 다르다");
        return v;
    }

    private static string String(this JsonElement o, string name) => o.Need(name, JsonValueKind.String).GetString()!;
    private static JsonElement Object(this JsonElement o, string name) => o.Need(name, JsonValueKind.Object);
    private static JsonElement.ArrayEnumerator Array(this JsonElement o, string name) => o.Need(name, JsonValueKind.Array).EnumerateArray();

    private static string? OptionalString(this JsonElement o, string name) =>
        o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static double Double(this JsonElement o, string name)
    {
        if (!o.Need(name, JsonValueKind.Number).TryGetDouble(out var d) || !double.IsFinite(d)) throw Bad($"{name} 는 수다");
        return d;
    }

    private static int Int(this JsonElement o, string name)
    {
        var d = o.Double(name);
        if (d != Math.Round(d) || d < int.MinValue || d > int.MaxValue) throw Bad($"{name} 는 정수다");
        return (int)d;
    }

    private static bool Bool(this JsonElement o, string name)
    {
        if (!o.TryGetProperty(name, out var v) || v.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) throw Bad($"{name} 는 참거짓이다");
        return v.GetBoolean();
    }

    private static byte[] Bytes(this JsonElement o, string name)
    {
        try
        {
            return Convert.FromBase64String(o.String(name));
        }
        catch (FormatException)
        {
            throw Bad($"{name} 가 base64 가 아니다");
        }
    }

    /// <summary>
    /// 정해진 모양으로 쓰는 JSON: 키는 이름 순(서수), 공백 없이, '/' 와 한글 같은 비ASCII 는 그대로 쓴다.
    /// Mac 의 JSONSerialization(.sortedKeys, .withoutEscapingSlashes)과 같은 바이트가 나오게 한다.
    /// 소수점 아래가 있는 수만 다르게 쓴다(Mac 은 17자리까지 쓴다). layout 에는 그런 수가 없다.
    /// </summary>
    private static class Json
    {
        public static byte[] Write(object? value)
        {
            var text = new StringBuilder();
            Append(text, value);
            return Encoding.UTF8.GetBytes(text.ToString());
        }

        private static void Append(StringBuilder text, object? value)
        {
            switch (value)
            {
                case null:
                    text.Append("null");
                    break;
                case string s:
                    AppendString(text, s);
                    break;
                case bool b:
                    text.Append(b ? "true" : "false");
                    break;
                case int i:
                    text.Append(i.ToString(CultureInfo.InvariantCulture));
                    break;
                case double d:
                    text.Append(Number(d));
                    break;
                case Dictionary<string, object?> o:
                    text.Append('{');
                    var first = true;
                    foreach (var key in o.Keys.Order(StringComparer.Ordinal))
                    {
                        if (!first) text.Append(',');
                        first = false;
                        AppendString(text, key);
                        text.Append(':');
                        Append(text, o[key]);
                    }
                    text.Append('}');
                    break;
                case IEnumerable items:
                    text.Append('[');
                    var head = true;
                    foreach (var item in items)
                    {
                        if (!head) text.Append(',');
                        head = false;
                        Append(text, item);
                    }
                    text.Append(']');
                    break;
                default:
                    throw new ArgumentException($"JSON 으로 쓸 수 없는 값: {value.GetType()}");
            }
        }

        private static string Number(double d)
        {
            if (!double.IsFinite(d)) throw new ArgumentException("JSON 에 넣을 수 없는 수");
            // 정수 값은 정수로 쓴다 (Mac 과 같다)
            if (d == Math.Floor(d) && Math.Abs(d) < 1e15) return ((long)d).ToString(CultureInfo.InvariantCulture);
            return d.ToString("R", CultureInfo.InvariantCulture).Replace('E', 'e');
        }

        private static void AppendString(StringBuilder text, string s)
        {
            text.Append('"');
            foreach (var c in s)
            {
                switch (c)
                {
                    case '"': text.Append("\\\""); break;
                    case '\\': text.Append("\\\\"); break;
                    case '\n': text.Append("\\n"); break;
                    case '\r': text.Append("\\r"); break;
                    case '\t': text.Append("\\t"); break;
                    case '\b': text.Append("\\b"); break;
                    case '\f': text.Append("\\f"); break;
                    case < ' ': text.Append($"\\u{(int)c:x4}"); break;
                    default: text.Append(c); break;
                }
            }
            text.Append('"');
        }
    }
}
