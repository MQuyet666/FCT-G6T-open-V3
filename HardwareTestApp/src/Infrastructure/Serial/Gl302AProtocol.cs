using System.Security.Cryptography;
using System.Text;
using FCT.G6T.Domain.Models;

namespace FCT.G6T.Infrastructure.Serial;

internal static class Gl302AProtocol
{
    public const int MinimumFrameLength = 7;
    public static readonly byte[] Header = { 0x1F, 0x2F, 0x3F };

    private const byte RequestMarker = 0xFF;
    private static readonly byte[] BaseAesKey =
    {
        0x2B, 0x7E, 0x15, 0x16, 0x29, 0xAE, 0xD2, 0xA6,
        0xAB, 0xF7, 0x15, 0x99, 0x09, 0xCF, 0x4F, 0x3C,
    };

    public static byte[] BuildHandshakeRequest()
    {
        return AppendCrc(new[] { Header[0], Header[1], Header[2], RequestMarker, (byte)Gl302ACommandCode.Handshake });
    }

    public static byte[] BuildSimpleRequest(Gl302AFunctionCode function, byte[]? payload = null)
    {
        var frame = new List<byte>
        {
            Header[0],
            Header[1],
            Header[2],
            RequestMarker,
            (byte)Gl302ACommandCode.Simple,
            (byte)function,
        };

        if (payload is { Length: > 0 })
        {
            frame.AddRange(payload);
        }

        return AppendCrc(frame.ToArray());
    }

    public static Gl302AResponse ParseResponse(
        string comPort,
        byte[] txFrame,
        byte[] rxFrame,
        string? gatewaySerial,
        IReadOnlyList<string> traceLines)
    {
        if (rxFrame.Length < MinimumFrameLength)
        {
            throw new InvalidDataException($"GL302A response qua ngan: {rxFrame.Length} bytes");
        }

        if (!rxFrame.AsSpan(0, Header.Length).SequenceEqual(Header))
        {
            throw new InvalidDataException("GL302A response header khong hop le.");
        }

        var expectedCrc = CalculateCrc(rxFrame.AsSpan(0, rxFrame.Length - 2));
        var actualCrcLe = (ushort)(rxFrame[^2] | (rxFrame[^1] << 8));
        var actualCrcBe = (ushort)((rxFrame[^2] << 8) | rxFrame[^1]);
        if (expectedCrc != actualCrcLe && expectedCrc != actualCrcBe)
        {
            throw new InvalidDataException($"GL302A CRC khong khop - expected 0x{expectedCrc:X4}, got LE=0x{actualCrcLe:X4} BE=0x{actualCrcBe:X4}");
        }

        var status = (Gl302AResponseStatus)rxFrame[3];
        var command = (Gl302ACommandCode)rxFrame[4];
        var encryptedPayload = rxFrame.Length > MinimumFrameLength
            ? rxFrame[5..^2]
            : Array.Empty<byte>();
        var payload = TryDecryptPayload(command, encryptedPayload, gatewaySerial);
        var report = TryParseSingleTestReport(payload);

        return new Gl302AResponse
        {
            ComPort = comPort,
            TxFrame = txFrame,
            RxFrame = rxFrame,
            Status = status,
            Command = command,
            EncryptedPayload = encryptedPayload,
            Payload = payload,
            TestReport = report,
            TraceLines = traceLines,
        };
    }

    public static byte[] BuildRunSingleTestPayload(Gl302AProductionTestId testId, byte[]? extraConfig)
    {
        var payload = new List<byte> { (byte)testId };
        if (extraConfig is { Length: > 0 })
        {
            payload.AddRange(extraConfig);
        }

        return payload.ToArray();
    }

    public static byte[] BuildSetDeviceIdPayload(string serial)
    {
        if (string.IsNullOrWhiteSpace(serial) || serial.Length != 12 || !serial.All(Uri.IsHexDigit))
        {
            throw new ArgumentException("Device ID phai la 12 ky tu ASCII hex.", nameof(serial));
        }

        return Encoding.ASCII.GetBytes(serial.ToUpperInvariant());
    }

    private static byte[] TryDecryptPayload(Gl302ACommandCode command, byte[] encryptedPayload, string? gatewaySerial)
    {
        if (command != Gl302ACommandCode.Return || encryptedPayload.Length == 0)
        {
            return encryptedPayload;
        }

        if (string.IsNullOrWhiteSpace(gatewaySerial))
        {
            return Array.Empty<byte>();
        }

        if (encryptedPayload.Length % 16 != 0)
        {
            throw new InvalidDataException("GL302A encrypted payload khong phai boi so 16 byte.");
        }

        using var aes = Aes.Create();
        aes.Mode = CipherMode.ECB;
        aes.Padding = PaddingMode.None;
        aes.Key = DeriveAesKey(gatewaySerial);

        using var decryptor = aes.CreateDecryptor();
        return decryptor.TransformFinalBlock(encryptedPayload, 0, encryptedPayload.Length);
    }

    private static Gl302ATestReport? TryParseSingleTestReport(byte[] payload)
    {
        if (payload.Length < 8 || payload[0] != 0xA1)
        {
            return null;
        }

        var offset = 8;
        var name = ReadLengthPrefixedString(payload, ref offset);
        var detail = ReadLengthPrefixedString(payload, ref offset);

        return new Gl302ATestReport
        {
            ReportType = payload[0],
            Version = payload[1],
            TestId = payload[2],
            Status = (Gl302ATestResultStatus)payload[3],
            Category = (Gl302ATestCategory)payload[4],
            Flags = payload[5],
            DurationMs = payload[6] | (payload[7] << 8),
            Name = name,
            Detail = detail,
        };
    }

    private static string ReadLengthPrefixedString(byte[] payload, ref int offset)
    {
        if (offset >= payload.Length)
        {
            return string.Empty;
        }

        var length = payload[offset++];
        if (length == 0 || offset >= payload.Length)
        {
            return string.Empty;
        }

        var available = Math.Min(length, payload.Length - offset);
        var value = Encoding.UTF8.GetString(payload, offset, available).TrimEnd('\0');
        offset += available;
        return value;
    }

    private static byte[] DeriveAesKey(string gatewaySerial)
    {
        var normalized = gatewaySerial.Trim().ToUpperInvariant();
        if (normalized.Length != 12 || !normalized.All(Uri.IsHexDigit))
        {
            throw new ArgumentException("Gateway serial phai la 12 ky tu ASCII hex.", nameof(gatewaySerial));
        }

        var key = BaseAesKey.ToArray();
        var crc = CalculateCrc(Encoding.ASCII.GetBytes(normalized));
        key[14] = (byte)((crc >> 8) & 0xFF);
        key[15] = (byte)(crc & 0xFF);
        return key;
    }

    private static byte[] AppendCrc(byte[] frameWithoutCrc)
    {
        var crc = CalculateCrc(frameWithoutCrc);
        var frame = new byte[frameWithoutCrc.Length + 2];
        Buffer.BlockCopy(frameWithoutCrc, 0, frame, 0, frameWithoutCrc.Length);
        frame[^2] = (byte)(crc & 0xFF);
        frame[^1] = (byte)((crc >> 8) & 0xFF);
        return frame;
    }

    private static ushort CalculateCrc(ReadOnlySpan<byte> data)
    {
        ushort crc = 0xFFFF;
        foreach (var value in data)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++)
            {
                if ((crc & 0x0001) != 0)
                {
                    crc = (ushort)((crc >> 1) ^ 0xA001);
                }
                else
                {
                    crc >>= 1;
                }
            }
        }

        return crc;
    }
}
