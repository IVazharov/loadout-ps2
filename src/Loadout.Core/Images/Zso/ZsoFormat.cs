using System.Buffers.Binary;

namespace Loadout.Images.Zso;

/// <summary>
/// ZSO, as OPL 1.2 reads it (modules/isofs/zso.c, after ARK-4's reader) and OPL's pc/ziso.py writes it: a 24-byte
/// header ("ZISO", header size 24, the image's size, block size 2048, version 1, the index's alignment), then an index of
/// one 32-bit entry per 2048-byte sector and one for the end, each the sector's place in the file shifted right by the
/// alignment, its top bit set when the sector is kept as it is rather than as an LZ4 block. OPL decodes a read's sectors
/// in place at the end of its buffer, so no sector may take more than 2048 bytes in the file, padding included.
/// </summary>
public static class ZsoFormat
{
    /// <summary>"ZISO", read as a little-endian number.</summary>
    public const uint Magic = 0x4F53495A;

    /// <summary>The header's size.</summary>
    public const int HeaderBytes = 24;

    /// <summary>A sector, the only block size OPL reads.</summary>
    public const int BlockBytes = 2048;

    /// <summary>The index entry's top bit: the sector is kept as it is.</summary>
    public const uint Stored = 0x80000000;

    /// <summary>
    /// The largest LZ4 block kept for a sector; a sector that doesn't encode below 95% of its size is kept as it is
    /// (OPL's ziso.py does the same).
    /// </summary>
    public const int CompressedMax = BlockBytes * 95 / 100;

    /// <summary>The index's size for an image: one entry per sector and one for the end.</summary>
    public static long IndexBytes(long imageBytes) => ((imageBytes / BlockBytes) + 1) * 4;

    /// <summary>The largest a ZSO of an image can be: every sector kept as it is.</summary>
    public static long MostBytes(long imageBytes) => HeaderBytes + IndexBytes(imageBytes) + imageBytes;

    /// <summary>
    /// The alignment a ZSO of up to <paramref name="fileBytes"/> needs: its index keeps 31 bits of each place, so a file
    /// over 2 GB has places in units of 2 bytes, over 4 GB of 4, and so on.
    /// </summary>
    public static int AlignFor(long fileBytes)
    {
        var align = 0;
        while ((fileBytes >> align) > int.MaxValue)
        {
            align++;
        }

        return align;
    }

    /// <summary>Writes the header of a ZSO of <paramref name="imageBytes"/> with places in units of 2^<paramref name="align"/> bytes.</summary>
    public static void WriteHeader(Span<byte> header, long imageBytes, int align)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(header, Magic);
        BinaryPrimitives.WriteUInt32LittleEndian(header[4..], HeaderBytes);
        BinaryPrimitives.WriteInt64LittleEndian(header[8..], imageBytes);
        BinaryPrimitives.WriteUInt32LittleEndian(header[16..], BlockBytes);
        header[20] = 1;
        header[21] = (byte)align;
        header[22] = 0;
        header[23] = 0;
    }

    /// <summary>Reads a ZSO header: the image's size and the index's alignment.</summary>
    /// <exception cref="InvalidDataException">It isn't a ZSO header OPL reads.</exception>
    public static (long ImageBytes, int Align) ReadHeader(ReadOnlySpan<byte> header)
    {
        if (header.Length < HeaderBytes || BinaryPrimitives.ReadUInt32LittleEndian(header) != Magic)
        {
            throw new InvalidDataException("It isn't a ZSO file.");
        }

        var imageBytes = BinaryPrimitives.ReadInt64LittleEndian(header[8..]);
        var align = header[21];
        if (BinaryPrimitives.ReadUInt32LittleEndian(header[4..]) != HeaderBytes
            || BinaryPrimitives.ReadUInt32LittleEndian(header[16..]) != BlockBytes
            || header[20] > 1
            || imageBytes <= 0
            || imageBytes % BlockBytes != 0
            || imageBytes / BlockBytes >= int.MaxValue / 4
            || align > 11)
        {
            throw new InvalidDataException("Its ZSO header is not one OPL reads.");
        }

        return (imageBytes, align);
    }
}

/// <summary>
/// The image inside a ZSO, read and seeked like the image itself. It checks what OPL needs as it reads: the index in
/// order, each sector at most 2048 bytes in the file, each LZ4 block whole. On a stream that can't seek, it reads in
/// order (each sector after the last one).
/// </summary>
public sealed class ZsoImageStream : Stream
{
    private readonly Stream _zso;
    private readonly bool _leaveOpen;
    private readonly uint[] _index;
    private readonly int _align;
    private readonly byte[] _stored = new byte[ZsoFormat.BlockBytes];
    private readonly byte[] _sector = new byte[ZsoFormat.BlockBytes];
    private long _zsoAt;
    private long _position;
    private long _sectorInBuffer = -1;

    /// <summary>Reads the header and index from <paramref name="zso"/>, which is at the ZSO's start.</summary>
    /// <exception cref="InvalidDataException">It isn't a ZSO OPL reads.</exception>
    public ZsoImageStream(Stream zso, bool leaveOpen = false)
    {
        ArgumentNullException.ThrowIfNull(zso);
        _zso = zso;
        _leaveOpen = leaveOpen;
        Span<byte> header = stackalloc byte[ZsoFormat.HeaderBytes];
        Fill(header);
        (Length, _align) = ZsoFormat.ReadHeader(header);
        var sectors = (int)(Length / ZsoFormat.BlockBytes);
        var index = new byte[(sectors + 1) * 4];
        Fill(index);
        _index = new uint[sectors + 1];
        for (var i = 0; i <= sectors; i++)
        {
            _index[i] = BinaryPrimitives.ReadUInt32LittleEndian(index.AsSpan(i * 4));
        }

        // The places run on, each sector taking 1 to 2048 bytes, the first after the index.
        if (Place(0) < ZsoFormat.HeaderBytes + index.Length)
        {
            throw Bad("its first sector overlaps its index");
        }

        for (var i = 0; i < sectors; i++)
        {
            var bytes = Place(i + 1) - Place(i);
            if (bytes <= 0 || bytes > ZsoFormat.BlockBytes || ((_index[i] & ZsoFormat.Stored) != 0 && bytes != ZsoFormat.BlockBytes))
            {
                throw Bad("sector " + i + " takes " + bytes + " bytes in it");
            }
        }
    }

    /// <summary>The image's size.</summary>
    public override long Length { get; }

    /// <summary>The ZSO file's size by its index: where its last sector ends.</summary>
    public long FileBytes => Place(_index.Length - 1);

    /// <summary>How many sectors are kept as they are, not as LZ4 blocks.</summary>
    public int StoredSectors => _index.Take(_index.Length - 1).Count(entry => (entry & ZsoFormat.Stored) != 0);

    public override bool CanRead => true;

    public override bool CanSeek => true;

    public override bool CanWrite => false;

    public override long Position
    {
        get => _position;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            _position = value;
        }
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        var done = 0;
        while (done < buffer.Length && _position < Length)
        {
            var sector = _position / ZsoFormat.BlockBytes;
            var within = (int)(_position % ZsoFormat.BlockBytes);
            var take = Math.Min(buffer.Length - done, ZsoFormat.BlockBytes - within);
            if (within == 0 && take == ZsoFormat.BlockBytes)
            {
                Decode((int)sector, buffer.Slice(done, ZsoFormat.BlockBytes));
            }
            else
            {
                if (_sectorInBuffer != sector)
                {
                    Decode((int)sector, _sector);
                    _sectorInBuffer = sector;
                }

                _sector.AsSpan(within, take).CopyTo(buffer[done..]);
            }

            done += take;
            _position += take;
        }

        return done;
    }

    public override long Seek(long offset, SeekOrigin origin) => Position = origin switch
    {
        SeekOrigin.Begin => offset,
        SeekOrigin.Current => _position + offset,
        SeekOrigin.End => Length + offset,
        _ => throw new ArgumentOutOfRangeException(nameof(origin)),
    };

    public override void Flush()
    {
    }

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_leaveOpen)
        {
            _zso.Dispose();
        }

        base.Dispose(disposing);
    }

    private long Place(int sector) => (long)(_index[sector] & ~ZsoFormat.Stored) << _align;

    private void Decode(int sector, Span<byte> into)
    {
        var at = Place(sector);
        var bytes = (int)(Place(sector + 1) - at);
        if (at != _zsoAt)
        {
            if (_zso.CanSeek)
            {
                _zso.Position = at;
                _zsoAt = at;
            }
            else if (at > _zsoAt)
            {
                Skip(at - _zsoAt);
            }
            else
            {
                throw new NotSupportedException("This ZSO can only be read in order.");
            }
        }

        var stored = _stored.AsSpan(0, bytes);
        Fill(stored);
        if ((_index[sector] & ZsoFormat.Stored) != 0)
        {
            stored.CopyTo(into);
            return;
        }

        int used;
        try
        {
            used = Lz4Block.Decode(stored, into);
        }
        catch (InvalidDataException ex)
        {
            throw Bad("sector " + sector + ": " + ex.Message);
        }

        // What follows the block is padding to the next place.
        if (bytes - used >= 1 << _align)
        {
            throw Bad("sector " + sector + "'s LZ4 block is shorter than its place");
        }
    }

    private void Fill(Span<byte> into)
    {
        try
        {
            _zso.ReadExactly(into);
        }
        catch (EndOfStreamException)
        {
            throw Bad("it ends early");
        }

        _zsoAt += into.Length;
    }

    private void Skip(long bytes)
    {
        Span<byte> discard = stackalloc byte[4096];
        while (bytes > 0)
        {
            var take = (int)Math.Min(bytes, discard.Length);
            Fill(discard[..take]);
            bytes -= take;
        }
    }

    private static InvalidDataException Bad(string why) => new("The ZSO is damaged: " + why + ".");
}
