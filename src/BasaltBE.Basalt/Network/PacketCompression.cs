using System.Buffers;
using System.IO.Compression;
using System.Runtime.InteropServices;
using BasaltBE.Protocol.Enums;
using Snappier;

namespace BasaltBE.Basalt.Network;

internal static class PacketCompression {
    private const int FastDeflateThresholdBytes = 2048;

    private static int igzipUnavailable;
    [ThreadStatic] private static IGzipBinding? igzipFast;
    [ThreadStatic] private static IGzipBinding? igzipBalanced;

    internal static PacketCompressionAlgorithm ParseAlgorithm(string? value) {
        if (string.IsNullOrWhiteSpace(value)) return PacketCompressionAlgorithm.Snappy;
        return value.Trim().ToLowerInvariant() switch {
            "snappy" => PacketCompressionAlgorithm.Snappy,
            "zlib" => PacketCompressionAlgorithm.ZLib,
            "none" => PacketCompressionAlgorithm.None,
            _ => throw new ArgumentException(
                $"Unsupported packet compression algorithm '{value}'. Expected 'snappy', 'zlib', or 'none'.",
                nameof(value)
            )
        };
    }

    internal static int GetMaxCompressedLength(PacketCompressionAlgorithm algorithm, int inputLength) {
        if (inputLength <= 0) return 1;
        return algorithm switch {
            PacketCompressionAlgorithm.Snappy => checked(1 + Snappy.GetMaxCompressedLength(inputLength)),
            PacketCompressionAlgorithm.ZLib => checked(1 + GetMaxDeflateLength(inputLength)),
            _ => checked(1 + inputLength)
        };
    }

    internal static bool TryCompress(
        PacketCompressionAlgorithm algorithm,
        ReadOnlySpan<byte> source,
        Span<byte> destination,
        out int bytesWritten
    ) {
        bytesWritten = 0;
        if (source.IsEmpty || destination.Length < 2) return false;

        if (algorithm == PacketCompressionAlgorithm.Snappy) {
            if (destination.Length < 1 + Snappy.GetMaxCompressedLength(source.Length)) return false;
            int written = Snappy.Compress(source, destination[1..]);
            if (written > 0 && written < source.Length) {
                destination[0] = (byte)PacketCompressionAlgorithm.Snappy;
                bytesWritten = written + 1;
                return true;
            }
            return false;
        }

        if (algorithm == PacketCompressionAlgorithm.ZLib) {
            if (TryCompressDeflateNative(source, destination[1..], out int written)) {
                if (written > 0 && written < source.Length) {
                    destination[0] = (byte)PacketCompressionAlgorithm.ZLib;
                    bytesWritten = written + 1;
                    return true;
                }
                return false;
            }

            if (TryCompressDeflateManaged(source, destination[1..], out written) && written > 0 && written < source.Length) {
                destination[0] = (byte)PacketCompressionAlgorithm.ZLib;
                bytesWritten = written + 1;
                return true;
            }
            return false;
        }

        return false;
    }

    internal static byte[] CompressToArray(
        PacketCompressionAlgorithm algorithm,
        ReadOnlySpan<byte> source,
        int threshold
    ) {
        if (algorithm is PacketCompressionAlgorithm.Snappy or PacketCompressionAlgorithm.ZLib &&
            source.Length >= threshold) {
            int maxLen = GetMaxCompressedLength(algorithm, source.Length);
            byte[] rented = ArrayPool<byte>.Shared.Rent(maxLen);
            try {
                if (TryCompress(algorithm, source, rented.AsSpan(0, maxLen), out int written))
                    return rented.AsSpan(0, written).ToArray();
            } finally {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }

        byte[] uncompressed = new byte[source.Length + 1];
        uncompressed[0] = unchecked((byte)PacketCompressionAlgorithm.None);
        source.CopyTo(uncompressed.AsSpan(1));
        return uncompressed;
    }

    internal static ReadOnlyMemory<byte> Decompress(
        PacketCompressionAlgorithm algorithm,
        ReadOnlyMemory<byte> compressed,
        int maximumLength,
        out byte[]? rentedBuffer
    ) {
        if (compressed.IsEmpty)
            throw new InvalidDataException("Compressed Bedrock packet batch is empty.");

        return algorithm switch {
            PacketCompressionAlgorithm.Snappy => DecompressSnappy(compressed.Span, maximumLength, out rentedBuffer),
            PacketCompressionAlgorithm.ZLib => DecompressDeflate(compressed, maximumLength, out rentedBuffer),
            _ => throw new InvalidDataException($"Unsupported Bedrock compression algorithm {algorithm}.")
        };
    }

    private static ReadOnlyMemory<byte> DecompressSnappy(
        ReadOnlySpan<byte> compressed,
        int maximumLength,
        out byte[]? rentedBuffer
    ) {
        rentedBuffer = null;
        int uncompressedLength;
        try {
            uncompressedLength = Snappy.GetUncompressedLength(compressed);
        } catch (Exception error) when (error is InvalidDataException or ArgumentException or IndexOutOfRangeException) {
            throw new InvalidDataException("Invalid Snappy Bedrock packet batch header.", error);
        }

        if (uncompressedLength <= 0)
            throw new InvalidDataException("Decompressed Bedrock packet batch is empty.");
        if (uncompressedLength > maximumLength)
            throw new InvalidDataException("Decompressed Bedrock packet batch exceeds the configured limit.");

        byte[] output = ArrayPool<byte>.Shared.Rent(uncompressedLength);
        try {
            int written = Snappy.Decompress(compressed, output.AsSpan(0, uncompressedLength));
            if (written != uncompressedLength)
                throw new InvalidDataException("Decompressed Snappy Bedrock packet batch length mismatch.");
            rentedBuffer = output;
            return output.AsMemory(0, written);
        } catch (Exception error) when (error is not InvalidDataException) {
            ArrayPool<byte>.Shared.Return(output);
            throw new InvalidDataException("Failed to decompress Snappy Bedrock packet batch.", error);
        } catch {
            ArrayPool<byte>.Shared.Return(output);
            throw;
        }
    }

    private static ReadOnlyMemory<byte> DecompressDeflate(
        ReadOnlyMemory<byte> compressed,
        int maximumLength,
        out byte[]? rentedBuffer
    ) {
        if (TryGetIGzip(fast: false, out IGzipBinding? igzip))
            return DecompressDeflateNative(igzip!, compressed.Span, maximumLength, out rentedBuffer);

        return DecompressDeflateManaged(compressed, maximumLength, out rentedBuffer);
    }

    private static ReadOnlyMemory<byte> DecompressDeflateNative(
        IGzipBinding igzip,
        ReadOnlySpan<byte> compressed,
        int maximumLength,
        out byte[]? rentedBuffer
    ) {
        rentedBuffer = null;
        int capacity = Math.Min(maximumLength, Math.Max(512, compressed.Length <= maximumLength / 4 ? compressed.Length * 4 : maximumLength));
        byte[] output = ArrayPool<byte>.Shared.Rent(capacity);
        try {
            while (true) {
                int targetLength = Math.Min(output.Length, maximumLength);
                IGzipResult result = igzip.Unpack(output.AsSpan(0, targetLength), compressed, out int written);
                if (result == IGzipResult.Success) {
                    if (written <= 0)
                        throw new InvalidDataException("Decompressed Bedrock packet batch is empty.");
                    rentedBuffer = output;
                    return output.AsMemory(0, written);
                }

                if (result == IGzipResult.InsufficientSpace) {
                    if (targetLength >= maximumLength)
                        throw new InvalidDataException("Decompressed Bedrock packet batch exceeds the configured limit.");
                    int nextCapacity = targetLength >= maximumLength / 2 ? maximumLength : targetLength * 2;
                    ArrayPool<byte>.Shared.Return(output);
                    output = ArrayPool<byte>.Shared.Rent(nextCapacity);
                    continue;
                }

                throw new InvalidDataException($"Failed to decompress ZLib Bedrock packet batch ({result}).");
            }
        } catch {
            ArrayPool<byte>.Shared.Return(output);
            throw;
        }
    }

    private static ReadOnlyMemory<byte> DecompressDeflateManaged(
        ReadOnlyMemory<byte> compressed,
        int maximumLength,
        out byte[]? rentedBuffer
    ) {
        rentedBuffer = null;
        byte[]? inputCopy = null;
        if (!MemoryMarshal.TryGetArray(compressed, out ArraySegment<byte> segment)) {
            inputCopy = ArrayPool<byte>.Shared.Rent(compressed.Length);
            compressed.Span.CopyTo(inputCopy);
            segment = new ArraySegment<byte>(inputCopy, 0, compressed.Length);
        }

        byte[] output = ArrayPool<byte>.Shared.Rent(Math.Max(256, Math.Min(compressed.Length * 2, maximumLength)));
        try {
            using MemoryStream compressedStream = new(segment.Array!, segment.Offset, segment.Count, writable: false);
            using DeflateStream decompressor = new(compressedStream, CompressionMode.Decompress);
            int length = 0;
            while (length < maximumLength) {
                if (length == output.Length) {
                    int nextCapacity = output.Length >= maximumLength / 2 ? maximumLength : output.Length * 2;
                    byte[] expanded = ArrayPool<byte>.Shared.Rent(nextCapacity);
                    output.AsSpan(0, length).CopyTo(expanded);
                    ArrayPool<byte>.Shared.Return(output);
                    output = expanded;
                }

                int read = decompressor.Read(output.AsSpan(
                    length,
                    Math.Min(output.Length - length, maximumLength - length)
                ));
                if (read == 0) break;
                length += read;
            }

            if (length == 0) throw new InvalidDataException("Decompressed Bedrock packet batch is empty.");
            if (length == maximumLength && decompressor.ReadByte() != -1)
                throw new InvalidDataException("Decompressed Bedrock packet batch exceeds the configured limit.");
            rentedBuffer = output;
            return output.AsMemory(0, length);
        } catch {
            ArrayPool<byte>.Shared.Return(output);
            throw;
        } finally {
            if (inputCopy is not null) ArrayPool<byte>.Shared.Return(inputCopy);
        }
    }

    private static int GetMaxDeflateLength(int inputLength) {
        if (TryGetIGzip(fast: inputLength < FastDeflateThresholdBytes, out IGzipBinding? igzip))
            return igzip!.MaxPackSize(inputLength);
        return checked(inputLength + (inputLength / 8) + 64);
    }

    private static bool TryCompressDeflateNative(ReadOnlySpan<byte> source, Span<byte> destination, out int written) {
        written = 0;
        if (!TryGetIGzip(fast: source.Length < FastDeflateThresholdBytes, out IGzipBinding? igzip))
            return false;

        written = igzip!.Pack(destination, source);
        return true;
    }

    private static bool TryCompressDeflateManaged(ReadOnlySpan<byte> source, Span<byte> destination, out int written) {
        written = 0;
        byte[] temp = ArrayPool<byte>.Shared.Rent(destination.Length);
        try {
            using MemoryStream ms = new(temp, 0, temp.Length, writable: true, publiclyVisible: true);
            using (DeflateStream deflater = new(ms, CompressionLevel.Fastest, leaveOpen: true))
                deflater.Write(source);
            int len = checked((int)ms.Position);
            if (len > destination.Length) return false;
            temp.AsSpan(0, len).CopyTo(destination);
            written = len;
            return true;
        } catch (NotSupportedException) {
            return false;
        } finally {
            ArrayPool<byte>.Shared.Return(temp);
        }
    }

    private static bool TryGetIGzip(bool fast, out IGzipBinding? binding) {
        if (Volatile.Read(ref igzipUnavailable) != 0) {
            binding = null;
            return false;
        }

        binding = fast ? igzipFast : igzipBalanced;
        if (binding is not null) return true;

        try {
            binding = new IGzipBinding(
                fast ? IGzipCompressionLevel.Level0 : IGzipCompressionLevel.Level1,
                IGzipFormat.Deflate
            );
            if (fast) igzipFast = binding;
            else igzipBalanced = binding;
            return true;
        } catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or TypeInitializationException or PlatformNotSupportedException) {
            Volatile.Write(ref igzipUnavailable, 1);
            binding = null;
            return false;
        }
    }
}
