using System.Text;

using DataStudio.Kafka.Core.Clusters;
using DataStudio.Kafka.Core.Decoding;
using DataStudio.Kafka.Core.Predicates;
using DataStudio.Kafka.Core.Redaction;
using DataStudio.Kafka.Core.Wire;

namespace DataStudio.Kafka.Core.Scanning;

/// <summary>
/// A key, header value or attribute as a match keeps it: text or hex, capped, or <c>null</c>, or masked. A masked field keeps no
/// unredacted copy and not even its length (decision 10.2).
/// </summary>
/// <param name="Text">The text (or <c>0x…</c> hex); <see langword="null" /> for a null or masked field.</param>
/// <param name="RedactedBy">The rule that masked it.</param>
/// <param name="Truncated">Whether <paramref name="Text" /> was cut at the cap.</param>
/// <param name="ByteLength">The field's length in bytes before the cap; 0 when masked.</param>
/// <param name="IsNull">Whether the value is null.</param>
internal readonly record struct KafkaMatchField(string? Text, string? RedactedBy, bool Truncated, int ByteLength, bool IsNull)
{
    /// <summary>A null value.</summary>
    public static KafkaMatchField Null { get; } = new(null, null, false, 0, true);

    /// <summary>Whether a rule masked the value.</summary>
    public bool IsRedacted => RedactedBy is not null;

    /// <summary>
    /// Whether the text is a faithful rendering of the bytes as a search literal would compare them: not null, not masked, not cut, and text
    /// (a binary header is kept as hex, whose length is never its byte length). The one rule the chips, the copied predicates and the
    /// correlation extractor all use, so that none of them can disagree.
    /// </summary>
    public bool IsLiteral => !IsNull && !IsRedacted && !Truncated && Text is { } text && Encoding.UTF8.GetByteCount(text) == ByteLength;

    /// <summary>A masked value.</summary>
    /// <param name="rule">The rule's name.</param>
    public static KafkaMatchField Masked(string rule) => new(null, rule, false, 0, false);

    /// <summary>How the field reads on a screen.</summary>
    public string Display => RedactedBy is not null ? KafkaMatchMasks.MaskPrefix + " " + RedactedBy + ")" : IsNull ? "null" : Text ?? string.Empty;
}

/// <summary>A header of a match.</summary>
/// <param name="Name">The header's name.</param>
/// <param name="Value">Its value.</param>
internal sealed record KafkaMatchHeader(string Name, KafkaMatchField Value);

/// <summary>
/// A record that matched, as every sink sees it (decision 9.8). It has no unredacted member, holds capped copies and never the wire
/// record's arrays, and only <see cref="KafkaMatchFactory" /> makes one (a convention test holds that).
/// </summary>
internal sealed class KafkaMatch
{
    internal KafkaMatch()
    {
    }

    /// <summary>The topic.</summary>
    public required string Topic { get; init; }

    /// <summary>The partition.</summary>
    public required int Partition { get; init; }

    /// <summary>The offset.</summary>
    public required long Offset { get; init; }

    /// <summary>The record's timestamp.</summary>
    public required DateTimeOffset Timestamp { get; init; }

    /// <summary>Whether the timestamp is the producer's or the broker's, or <see cref="WireTimestampType.NotAvailable" />: a record with none has <see cref="Timestamp" /> at the epoch, which is not a time.</summary>
    public required WireTimestampType TimestampType { get; init; }

    /// <summary>Whether the record has a timestamp at all: a record of an old format (before Kafka 0.10) has none; a <c>LogAppendTime</c> record has the broker's, through either driver.</summary>
    public bool HasTimestamp => TimestampType != WireTimestampType.NotAvailable;

    /// <summary>The leader epoch, when known.</summary>
    public int? LeaderEpoch { get; init; }

    /// <summary>The key.</summary>
    public required KafkaMatchField Key { get; init; }

    /// <summary>How the topic's keys are written; "(assumed)" when the host declared nothing.</summary>
    public required string KeyFormat { get; init; }

    /// <summary>The headers, at most 64 and within the match's budget.</summary>
    public required IReadOnlyList<KafkaMatchHeader> Headers { get; init; }

    /// <summary>How many headers beyond the first 64, or beyond the match's budget, were left out.</summary>
    public int HeadersOmitted { get; init; }

    /// <summary>What kind of thing the value is.</summary>
    public required KafkaValueKind ValueKind { get; init; }

    /// <summary>The value's format: <c>JSON</c>, <c>CloudEvents (structured)</c>, a decoder's name.</summary>
    public required string ValueFormat { get; init; }

    /// <summary>The value's length in bytes.</summary>
    public required int ValueLength { get; init; }

    /// <summary>The schema id of a wire-format value.</summary>
    public int? SchemaId { get; init; }

    /// <summary>Why the value could not be decoded, when it could not.</summary>
    public KafkaUndecodableReason? UndecodableReason { get; init; }

    /// <summary>The CloudEvents attributes, when the record is one.</summary>
    public IReadOnlyList<KafkaMatchHeader> CloudEventAttributes { get; init; } = [];

    /// <summary>How many attributes beyond the first 64, or beyond the match's budget, were left out.</summary>
    public int CloudEventAttributesOmitted { get; init; }

    /// <summary>How the record carries its CloudEvent.</summary>
    public CloudEventMode CloudEventMode { get; init; }

    /// <summary>The W3C trace context in the headers, when there is one.</summary>
    public KafkaTraceContext? Trace { get; init; }

    /// <summary>The value's text, up to the match cap: only for a visitor who may read payloads, and never when a rule could not be applied to it.</summary>
    public string? ValueText { get; init; }

    /// <summary>Hex of a binary value's first bytes: only for a visitor who may read payloads.</summary>
    public string? ValuePreview { get; init; }

    /// <summary>Whether <see cref="ValueText" /> or <see cref="ValuePreview" /> was cut at the cap; the record detail reads it whole.</summary>
    public bool ValueTruncated { get; init; }

    /// <summary>The rule that made the engine withhold the value (decision 10.2: fail closed).</summary>
    public string? ValueWithheldBy { get; init; }

    /// <summary>Whether <see cref="ValueText" /> is JSON (written compactly when a rule masked part of it) or text.</summary>
    public KafkaValueTextKind? ValueTextKind { get; init; }

    /// <summary>The nodes a JSON-path rule masked in the value, at most 64; the text holds the mask in their place.</summary>
    public IReadOnlyList<KafkaMaskedPath> MaskedPaths { get; init; } = [];

    /// <summary>How many masked nodes are not in <see cref="MaskedPaths" />.</summary>
    public int MaskedPathsOmitted { get; init; }

    /// <summary>The distinct names of the rules that masked something in the value: a path, <c>pattern phone</c>.</summary>
    public IReadOnlyList<string> ValueMaskedBy { get; init; } = [];

    /// <summary>Whether the value shown is a CloudEvent's data and not the record's value.</summary>
    public bool ValueIsCloudEventData { get; init; }

    /// <summary>Whether the scan or read that made this match had the payload grant: a match read under the envelope alone holds no value, and showing it is no view of one.</summary>
    public bool ReadWithPayload { get; init; }
}

/// <summary>Where a match's value is masked: the rule the view and the correlation extractor share.</summary>
internal static class KafkaMatchMasks
{
    /// <summary>The text a mask writes in place of a part of a value; a literal containing it is never a faithful copy.</summary>
    public const string MaskPrefix = "••• (redacted by";

    /// <summary>Whether the node at <paramref name="segments" /> is a masked node or lies under one: a mask replaces the whole subtree.</summary>
    /// <param name="match">The match.</param>
    /// <param name="segments">The node's path: a member name, or <see langword="null" /> and an index.</param>
    public static bool IsMasked(KafkaMatch match, IReadOnlyList<(string? Key, int Index)> segments)
    {
        ArgumentNullException.ThrowIfNull(match);
        ArgumentNullException.ThrowIfNull(segments);

        foreach (KafkaMaskedPath masked in match.MaskedPaths)
        {
            if (masked.Steps.Count <= segments.Count && StartsWith(segments, masked.Steps))
            {
                return true;
            }
        }

        // The paths beyond the first 64 are counted and not kept: with some left out, no node can be proved unmasked.
        return match.MaskedPathsOmitted > 0;
    }

    private static bool StartsWith(IReadOnlyList<(string? Key, int Index)> segments, IReadOnlyList<JsonPathStep> prefix)
    {
        for (int i = 0; i < prefix.Count; i++)
        {
            bool same = prefix[i] switch
            {
                JsonMemberStep member => segments[i].Key is { } key && string.Equals(key, member.Name, StringComparison.OrdinalIgnoreCase),
                JsonIndexStep index => segments[i].Key is null && segments[i].Index == index.Index,
                _ => false,
            };

            if (!same)
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>Everything the engine knows about one topic of a scan.</summary>
internal sealed class TopicScanContext
{
    /// <summary>Creates a topic's context.</summary>
    /// <param name="topic">The topic.</param>
    /// <param name="descriptor">What the host declared.</param>
    /// <param name="redactor">Its redaction rules.</param>
    /// <param name="predicate">The predicate compiled for it.</param>
    /// <param name="decoder">Its declared decoder, resolved.</param>
    /// <param name="grant">What this topic is read under: a scan whose topics have their own predicates (D42) has their own grants too.
    /// <see cref="KafkaReadGrant.Envelope" /> when not given: a context made outside a scanner reads no value.</param>
    public TopicScanContext(
        string topic,
        KafkaTopicDescriptor descriptor,
        IKafkaRedactor redactor,
        CompiledPredicate predicate,
        IKafkaRecordDecoder? decoder,
        KafkaReadGrant grant = KafkaReadGrant.Envelope)
    {
        Topic = topic;
        Descriptor = descriptor;
        Redactor = redactor ?? throw new ArgumentNullException(nameof(redactor));
        Predicate = predicate;
        Decoder = decoder;
        Grant = grant;
    }

    /// <summary>What this topic is read under: every read of a record in this topic, its payload included, asks this and never the request's.</summary>
    public KafkaReadGrant Grant { get; }

    /// <summary>The topic.</summary>
    public string Topic { get; }

    /// <summary>What the host declared.</summary>
    public KafkaTopicDescriptor Descriptor { get; }

    /// <summary>The redaction rules. There is always one: no match exists without it.</summary>
    public IKafkaRedactor Redactor { get; }

    /// <summary>The predicate.</summary>
    public CompiledPredicate Predicate { get; }

    /// <summary>The declared decoder.</summary>
    public IKafkaRecordDecoder? Decoder { get; }

    /// <summary>Whether the topic declared structured CloudEvents.</summary>
    public bool DeclaresCloudEvents => KafkaDecoders.BuiltInKind(Decoder) == KafkaBuiltInDecoder.CloudEvents;
}

/// <summary>
/// The only way to a <see cref="KafkaMatch" /> (decision 10.2): redaction runs here, before the match exists, so no sink can see a record
/// that was not redacted. Fields are capped (key 1 KiB, a header value 4 KiB, 64 headers, an attribute 1 KiB, a value at the match cap)
/// and copied, so a kept match never pins a large value.
/// </summary>
internal static class KafkaMatchFactory
{
    /// <summary>The most bytes of a key kept.</summary>
    public const int MaxKeyBytes = 1_024;

    /// <summary>The most bytes of a header value kept.</summary>
    public const int MaxHeaderBytes = 4_096;

    /// <summary>The most headers kept.</summary>
    public const int MaxHeaders = 64;

    /// <summary>The most bytes of a CloudEvents attribute kept.</summary>
    public const int MaxAttributeBytes = 1_024;

    /// <summary>The most CloudEvents attributes kept; the count of the rest is kept.</summary>
    public const int MaxAttributes = 64;

    /// <summary>The most characters of a header's or an attribute's name kept.</summary>
    public const int MaxNameChars = 256;

    /// <summary>The most bytes the paths of masked nodes may take in all; the rest are counted.</summary>
    public const int MaxMaskedPathBytes = 4_096;

    /// <summary>Makes the match of a record that satisfied the predicate.</summary>
    /// <param name="record">The record; it is not kept.</param>
    /// <param name="topic">The topic's context: its redactor, key format and decoder.</param>
    /// <param name="grant">What the visitor may read.</param>
    /// <param name="limits">The scan's caps.</param>
    /// <param name="counters">Counts the decodes.</param>
    /// <param name="onDecoderFailed">Told when a host decoder throws.</param>
    /// <param name="evaluated">The record as the predicate judged it: its value, and the payload rules applied to it, are reused when it read them, so that a host decoder runs once per matching record.</param>
    /// <param name="focusValueBytes">For the one record a record read was asked for: the value part may hold this many bytes whatever is left of the match's budget.</param>
    /// <param name="onRedactionFailed">Told when a payload rule could not be applied.</param>
    public static KafkaMatch Create(
        WireRecord record,
        TopicScanContext topic,
        KafkaReadGrant grant,
        KafkaScanLimits limits,
        DecodeCounters counters,
        Action<Exception>? onDecoderFailed = null,
        RecordEvaluationContext? evaluated = null,
        int focusValueBytes = 0,
        Action<RedactedValue>? onRedactionFailed = null)
    {
        ArgumentNullException.ThrowIfNull(topic);
        IKafkaRedactor redactor = topic.Redactor;
        KafkaKeyFormat keyFormat = topic.Descriptor.KeyFormat;

        // One budget for everything the match keeps, in UTF-8 bytes (decision 9.8): the key, the headers, the attributes and then the value,
        // each cut with its count of what was left out. What a match holds is therefore at most c, whatever the record carries.
        int budget = limits.MaxMatchBytes;

        // The key.
        KafkaMatchField key;

        if (record.Key is null)
        {
            key = KafkaMatchField.Null;
        }
        else if (redactor.ForKey() is { } keyRule)
        {
            key = KafkaMatchField.Masked(keyRule.Name);
        }
        else
        {
            key = Capture(keyFormat.TryFormat(record.Key, out string? formatted) && formatted is not null ? Encoding.UTF8.GetBytes(formatted) : null, record.Key, Math.Min(MaxKeyBytes, budget));
            budget -= Spent(key);
        }

        // The headers.
        List<KafkaMatchHeader> headers = [];
        int omitted = 0;

        foreach (WireHeader header in record.Headers)
        {
            string name = CutName(header.Name, MaxNameChars);
            int nameCost = Encoding.UTF8.GetByteCount(name);

            if (headers.Count >= MaxHeaders || nameCost > budget)
            {
                omitted++;
                continue;
            }

            KafkaMatchField value = header.Value is null ? KafkaMatchField.Null
                : redactor.ForHeader(header.Name) is { } rule ? KafkaMatchField.Masked(rule.Name)
                : Capture(null, header.Value, Math.Min(MaxHeaderBytes, budget - nameCost));

            headers.Add(new KafkaMatchHeader(name, value));
            budget -= nameCost + Spent(value);
        }

        // The value: its kind and length always, its CloudEvents attributes, and its text only under the payload grant. The value is whole
        // here; the payload rules see all of it, and only then is it cut to what the match may keep.
        RecordValue decoded = evaluated?.ComputedValue
            ?? ValueDetector.DetectValue(
                record,
                new ValueDetection(grant, topic.Decoder, limits.MaxDecodeBytes, Math.Max(0, budget), counters, onDecoderFailed, redactor));

        RedactedValue? redacted = null;

        if (grant.HasFlag(KafkaReadGrant.Payload) && redactor.HasPayloadRules
            && (evaluated is null || !evaluated.TryGetComputedRedaction(decoded, out redacted)))
        {
            redacted = PayloadRedactor.Apply(decoded, redactor, PayloadRedactor.Budget, limits.MaxDecodeBytes);

            if (redacted is not null)
            {
                counters.ValueRedacted++;

                if (redacted.WithheldBy is not null)
                {
                    onRedactionFailed?.Invoke(redacted);
                }
            }
        }

        List<KafkaMatchHeader> attributes = [];
        int attributesOmitted = 0;

        if (decoded.CloudEvent is { } view)
        {
            foreach (KafkaCloudEvent cloudEvent in view.Events.Take(1))
            {
                foreach (KeyValuePair<string, string> attribute in cloudEvent.Attributes.OrderBy(static x => x.Key, StringComparer.Ordinal))
                {
                    string name = CutName(attribute.Key, MaxNameChars);
                    int nameCost = Encoding.UTF8.GetByteCount(name);

                    if (attributes.Count >= MaxAttributes || nameCost > budget)
                    {
                        attributesOmitted++;
                        continue;
                    }

                    KafkaMatchField value = redactor.ForCloudEvent(attribute.Key) is { } rule
                        ? KafkaMatchField.Masked(rule.Name)
                        : Capture(Encoding.UTF8.GetBytes(attribute.Value), null, Math.Min(MaxAttributeBytes, budget - nameCost));
                    attributes.Add(new KafkaMatchHeader(name, value));
                    budget -= nameCost + Spent(value);
                }
            }
        }

        // The value gets what is left, or the focus budget when the record is the one a record read was asked for.
        string? text = null;
        string? preview = decoded.Preview;
        bool truncated = decoded.Cut;
        string? withheld = null;
        KafkaValueTextKind? textKind = null;
        // What the masks say (the paths of masked nodes, the names of the rules) is part of what the match keeps: it is counted against the
        // budget, and the paths are bounded by themselves, the rest being counted.
        IReadOnlyList<KafkaMaskedPath> maskedPaths = [];
        IReadOnlyList<string> maskedBy = [];
        int maskedOmitted = 0;

        if (redacted is not null)
        {
            List<KafkaMaskedPath> keptPaths = [];
            int pathBytes = 0;
            bool full = false;
            maskedOmitted = redacted.MaskedPathsOmitted;

            foreach (KafkaMaskedPath masked in redacted.MaskedPaths)
            {
                int cost = Encoding.UTF8.GetByteCount(masked.Text) + Encoding.UTF8.GetByteCount(masked.Rule);

                if (full || pathBytes + cost > MaxMaskedPathBytes)
                {
                    full = true;
                    maskedOmitted++;
                    continue;
                }

                keptPaths.Add(masked);
                pathBytes += cost;
            }

            maskedPaths = keptPaths;
            maskedBy = redacted.MaskedBy;
            budget -= pathBytes + redacted.MaskedBy.Sum(static x => Encoding.UTF8.GetByteCount(x));
        }

        int valueBudget = Math.Max(Math.Max(0, budget), focusValueBytes);

        if (redacted is { WithheldBy: { } by })
        {
            // A rule that could not be applied withholds the value whole: no text, no preview, no length of any part.
            withheld = by;
            preview = null;
            truncated = false;
        }
        else if (redacted is not null)
        {
            textKind = redacted.TextKind;
            text = redacted.Text;

            if (text is not null && Encoding.UTF8.GetByteCount(text) > valueBudget)
            {
                text = Cut(text, valueBudget);
                truncated = true;
            }
        }
        else if (decoded.Utf8 is { } bytes)
        {
            textKind = decoded.Kind == KafkaValueKind.Json ? KafkaValueTextKind.Json : KafkaValueTextKind.Text;
            (text, bool cut) = ValueDetector.KeepText(bytes, valueBudget);
            truncated |= cut;
        }

        if (preview is not null && Encoding.UTF8.GetByteCount(preview) > valueBudget)
        {
            preview = Cut(preview, valueBudget);
            truncated = true;
        }

        return new KafkaMatch
        {
            Topic = record.Topic,
            Partition = record.Partition,
            Offset = record.Offset,
            Timestamp = DateTimeOffset.FromUnixTimeMilliseconds(Math.Max(0, record.TimestampMs)),
            TimestampType = record.TimestampType,
            LeaderEpoch = record.LeaderEpoch,
            Key = key,
            KeyFormat = topic.Descriptor.KeyFormatDeclared ? keyFormat.Name : KafkaEngineText.KeyFormatAssumed(keyFormat.Name),
            Headers = headers,
            HeadersOmitted = omitted,
            ValueKind = decoded.Kind,
            ValueFormat = decoded.FormatName,
            ValueLength = decoded.Length,
            SchemaId = decoded.SchemaId,
            UndecodableReason = decoded.Reason,
            ValueTextKind = textKind,
            MaskedPaths = maskedPaths,
            MaskedPathsOmitted = maskedOmitted,
            ValueMaskedBy = maskedBy,
            ValueIsCloudEventData = decoded.IsCloudEventData,
            CloudEventAttributes = attributes,
            CloudEventAttributesOmitted = attributesOmitted,
            CloudEventMode = decoded.CloudEvent?.Mode ?? CloudEventMode.None,
            Trace = HeaderDecoder.FindTrace(record.Headers.Where(x => redactor.ForHeader(x.Name) is null).Select(static x => KeyValuePair.Create(x.Name, x.Value))),
            ValueText = text,
            ValuePreview = preview,
            ValueTruncated = truncated,
            ValueWithheldBy = withheld,
            ReadWithPayload = grant.HasFlag(KafkaReadGrant.Payload),
        };
    }

    /// <summary>A name cut at <paramref name="maxChars" /> characters, not in the middle of a surrogate pair.</summary>
    private static string CutName(string name, int maxChars)
    {
        if (name.Length <= maxChars)
        {
            return name;
        }

        int length = char.IsHighSurrogate(name[maxChars - 1]) ? maxChars - 1 : maxChars;
        return name[..length];
    }

    /// <summary>The bytes a kept field spends of the match's budget: its text in UTF-8 (a masked or null field keeps none).</summary>
    private static int Spent(KafkaMatchField field) => field.Text is { } text ? Encoding.UTF8.GetByteCount(text) : 0;

    /// <summary>At most <paramref name="maxBytes" /> bytes of UTF-8 of <paramref name="text" />, cut between characters.</summary>
    private static string Cut(string text, int maxBytes)
    {
        if (text.Length <= maxBytes / 3 || Encoding.UTF8.GetByteCount(text) <= maxBytes)
        {
            return text;
        }

        int used = 0;
        int index = 0;

        while (index < text.Length)
        {
            int length = char.IsHighSurrogate(text[index]) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]) ? 2 : 1;
            int bytes = Encoding.UTF8.GetByteCount(text.AsSpan(index, length));

            if (used + bytes > maxBytes)
            {
                break;
            }

            used += bytes;
            index += length;
        }

        return text[..index];
    }

    /// <summary>A capped copy: <paramref name="textBytes" /> when the field is text, else hex of <paramref name="raw" />; at most <paramref name="max" /> bytes of text.</summary>
    private static KafkaMatchField Capture(byte[]? textBytes, byte[]? raw, int max)
    {
        max = Math.Max(0, max);

        if (textBytes is not null)
        {
            (string text, bool cut) = ValueDetector.KeepText(textBytes, max);
            return new KafkaMatchField(text, null, cut, textBytes.Length, false);
        }

        byte[] bytes = raw ?? [];

        if (HeaderDecoder.TryText(bytes, out string headerText))
        {
            (string text, bool cut) = ValueDetector.KeepText(Encoding.UTF8.GetBytes(headerText), max);
            return new KafkaMatchField(text, null, cut, bytes.Length, false);
        }

        string hex = HeaderDecoder.Hex(bytes);
        bool hexCut = bytes.Length > HeaderDecoder.MaxHexBytes;

        if (hex.Length > max)
        {
            hex = hex[..max];
            hexCut = true;
        }

        return new KafkaMatchField(hex, null, hexCut, bytes.Length, false);
    }
}

/// <summary>
/// The matches a scan kept: at most <c>MaxMatches</c>, read by index range (decision 9.8). In <b>ring</b> mode (a live tail, D-M5 decision 3.4)
/// it never refuses: the oldest kept match is evicted to make room, every match has a sequence number from 0 in the order it was added, and a
/// reader asks for the matches from a sequence on and is told how many it missed. Without the ring the store is append-only and its behaviour is
/// exactly what a search always had: the sequence of a match is its index, and nothing is ever skipped.
/// </summary>
/// <param name="capacity">The most matches kept.</param>
/// <param name="ring">Whether a full store evicts its oldest match instead of refusing the new one.</param>
internal sealed class KafkaMatchStore(int capacity, bool ring = false)
{
    private readonly Lock gate = new();

    // A circular buffer that grows on demand up to the capacity, so a search with a large MaxMatches that finds three does not hold the array.
    private KafkaMatch[] buffer = new KafkaMatch[Math.Clamp(capacity, 1, 16)];
    private int head;
    private int count;
    private long added;

    /// <summary>The most matches kept.</summary>
    public int Capacity { get; } = capacity;

    /// <summary>Whether a full store evicts its oldest match.</summary>
    public bool IsRing { get; } = ring;

    /// <summary>How many are kept.</summary>
    public int Count
    {
        get
        {
            lock (gate)
            {
                return count;
            }
        }
    }

    /// <summary>How many matches were ever added, kept or evicted since. The sequence of the next match.</summary>
    public long Added
    {
        get
        {
            lock (gate)
            {
                return added;
            }
        }
    }

    /// <summary>How many matches were evicted to make room. Always 0 without the ring.</summary>
    public long Evicted
    {
        get
        {
            lock (gate)
            {
                return added - count;
            }
        }
    }

    /// <summary>Whether the store is full.</summary>
    public bool IsFull => Count >= Capacity;

    /// <summary>Adds a match: false when the store is full and is not a ring, always true in ring mode.</summary>
    /// <param name="match">The match.</param>
    public bool TryAdd(KafkaMatch match)
    {
        lock (gate)
        {
            if (count >= Capacity)
            {
                if (!IsRing)
                {
                    return false;
                }

                // The oldest match is overwritten by the newest, and the head moves on.
                buffer[head] = match;
                head = (head + 1) % buffer.Length;
                added++;
                return true;
            }

            if (count == buffer.Length)
            {
                Grow();
            }

            buffer[(head + count) % buffer.Length] = match;
            count++;
            added++;
            return true;
        }
    }

    /// <summary>The matches from an index on (a ring's kept matches are numbered from its oldest).</summary>
    /// <param name="from">The first index.</param>
    public IReadOnlyList<KafkaMatch> From(int from)
    {
        lock (gate)
        {
            return from >= count ? [] : Copy(Math.Max(0, from));
        }
    }

    /// <summary>
    /// The kept matches whose sequence is at least <paramref name="sequence" />, oldest first. A ring may already have evicted some of them;
    /// <paramref name="skipped" /> is how many matches with a sequence at or above the one asked for were evicted before they could be read.
    /// Without the ring nothing is evicted, <paramref name="skipped" /> is 0 and this is <see cref="From(int)" />. The next call asks for
    /// <c>sequence + skipped + the result's count</c>.
    /// </summary>
    /// <param name="sequence">The first sequence wanted.</param>
    /// <param name="skipped">How many matches from that sequence on were evicted unread.</param>
    public IReadOnlyList<KafkaMatch> From(long sequence, out long skipped)
    {
        lock (gate)
        {
            long firstKept = added - count;
            skipped = Math.Max(0, firstKept - sequence);
            long index = Math.Max(0, sequence - firstKept);
            return index >= count ? [] : Copy((int) index);
        }
    }

    private List<KafkaMatch> Copy(int from)
    {
        List<KafkaMatch> list = new(count - from);

        for (int i = from; i < count; i++)
        {
            list.Add(buffer[(head + i) % buffer.Length]);
        }

        return list;
    }

    private void Grow()
    {
        KafkaMatch[] bigger = new KafkaMatch[Math.Min(Capacity, buffer.Length * 2)];

        for (int i = 0; i < count; i++)
        {
            bigger[i] = buffer[(head + i) % buffer.Length];
        }

        buffer = bigger;
        head = 0;
    }
}
