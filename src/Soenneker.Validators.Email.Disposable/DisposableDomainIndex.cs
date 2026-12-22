using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Soenneker.Extensions.Task;
using Soenneker.Extensions.ValueTask;
using Soenneker.Utils.File;
using Soenneker.Utils.File.Abstract;

namespace Soenneker.Validators.Email.Disposable;

internal sealed class DisposableDomainIndex
{
    private readonly byte[]? _data;
    private readonly uint[]? _slots;
    private readonly HashSet<string>? _fallback;

    private DisposableDomainIndex(byte[] data, uint[] slots)
    {
        _data = data;
        _slots = slots;
    }

    private DisposableDomainIndex(HashSet<string> fallback) => _fallback = fallback;

    internal static async ValueTask<DisposableDomainIndex> Load(IFileUtil file, string path, CancellationToken token)
    {
        if (file is FileUtil && await file.GetSize(path, token).NoSync() is < (1 << 24))
        {
            byte[] data = await file.ReadToBytes(path, cancellationToken: token).NoSync();
            if (TryBuild(data, token) is { } index)
                return index;
        }

        // Custom providers may supply their own comparer. Preserve the normal text reader for other encodings.
        return new DisposableDomainIndex(await file.ReadToHashSet(path, StringComparer.InvariantCultureIgnoreCase, cancellationToken: token).NoSync());
    }

    private static DisposableDomainIndex? TryBuild(byte[] data, CancellationToken token)
    {
        // Store the high hash byte and a one-based 24-bit offset. Zero denotes an empty slot.
        // A fingerprint match always requires comparing the original domain.
        ReadOnlySpan<byte> text = data;
        if (text.Length >= 1 << 24 || !Ascii.IsValid(text))
            return null;

        int lines = text.Count((byte)'\n') + 1;
        if (lines > 1 << 20)
            return null;

        var slots = new uint[BitOperations.RoundUpToPowerOf2((uint)lines * 2)];
        int mask = slots.Length - 1;
        int start = 0;
        Span<char> buffer = stackalloc char[byte.MaxValue];
        while (start < text.Length)
        {
            token.ThrowIfCancellationRequested();
            int end = text[start..].IndexOf((byte)'\n');
            end = end < 0 ? text.Length : start + end;
            ReadOnlySpan<byte> line = text[start..end];
            if (!line.IsEmpty && line[^1] == '\r')
                line = line[..^1];

            if (line.Length > byte.MaxValue || line.ContainsAnyExceptInRange((byte)'!', (byte)'~'))
                return null;

            if (!line.IsEmpty)
            {
                Ascii.ToUtf16(line, buffer, out int written);
                uint hash = (uint)string.GetHashCode(buffer[..written], StringComparison.InvariantCultureIgnoreCase);
                int slot = (int)hash & mask;
                // Bound probe chains even for replacement files full of duplicate lines.
                int probes = 0;
                while (slots[slot] != 0)
                {
                    if (++probes > 64)
                        return null;

                    slot = (slot + 1) & mask;
                }

                slots[slot] = (hash & 0xFF000000u) | (uint)(start + 1);
            }

            start = end + 1;
        }

        return new DisposableDomainIndex(data, slots);
    }

    internal bool Contains(string domain) => _fallback?.Contains(domain) ?? Contains(domain.AsSpan());

    internal bool Contains(ReadOnlySpan<char> domain)
    {
        if (_slots is null)
            return _fallback!.TryGetAlternateLookup<ReadOnlySpan<char>>(out var lookup)
                ? lookup.Contains(domain)
                : _fallback.Contains(domain.ToString());

        uint hash = (uint)string.GetHashCode(domain, StringComparison.InvariantCultureIgnoreCase);
        int mask = _slots.Length - 1;
        int slot = (int)hash & mask;
        uint entry;
        while ((entry = _slots[slot]) != 0)
        {
            if ((entry >> 24) == (hash >> 24) && Matches(entry, domain))
                return true;

            slot = (slot + 1) & mask;
        }

        return false;
    }

    private bool Matches(uint entry, ReadOnlySpan<char> domain)
    {
        ReadOnlySpan<byte> tail = _data.AsSpan((int)(entry & 0xFFFFFF) - 1);
        int end = tail.IndexOfAny((byte)'\r', (byte)'\n');
        ReadOnlySpan<byte> key = end < 0 ? tail : tail[..end];
        if (Ascii.EqualsIgnoreCase(key, domain))
            return true;

        // Invariant comparisons can equate strings of different lengths, including ignorable characters.
        Span<char> buffer = stackalloc char[byte.MaxValue];
        Ascii.ToUtf16(key, buffer, out int written);
        return domain.Equals(buffer[..written], StringComparison.InvariantCultureIgnoreCase);
    }
}
