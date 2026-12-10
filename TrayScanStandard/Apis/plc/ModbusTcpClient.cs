using System.Buffers.Binary;
using System.IO;
using System.Net.Sockets;

namespace TrayScanStandard.Apis.Plc;

/// <summary>245 register contract: 0x03 reads one holding register; 0x06 writes one.</summary>
public sealed class ModbusTcpClient(PlcSettings settings)
{
    private int _transaction;

    public async Task<ushort> ReadTriggerAsync(CancellationToken token)
    {
        var pdu = await ExchangeAsync(3, (ushort)settings.TriggerAddress, 1, token).ConfigureAwait(false);
        if (pdu.Length != 4 || pdu[1] != 2) throw new IOException("Modbus读寄存器响应格式错误。");
        return BinaryPrimitives.ReadUInt16BigEndian(pdu.AsSpan(2));
    }

    public async Task WriteResultAsync(ushort value, CancellationToken token)
    {
        var pdu = await ExchangeAsync(6, (ushort)settings.ResultAddress, value, token).ConfigureAwait(false);
        if (pdu.Length != 5 || BinaryPrimitives.ReadUInt16BigEndian(pdu.AsSpan(1)) != settings.ResultAddress ||
            BinaryPrimitives.ReadUInt16BigEndian(pdu.AsSpan(3)) != value)
            throw new IOException("Modbus写寄存器回显不匹配。");
    }

    private async Task<byte[]> ExchangeAsync(byte function, ushort address, ushort value, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(settings.TimeoutMs);
        var ct = timeout.Token;
        using var client = new TcpClient();
        await client.ConnectAsync(settings.PlcIp, settings.ModbusPort, ct).ConfigureAwait(false);
        using var stream = client.GetStream();
        var tx = unchecked((ushort)Interlocked.Increment(ref _transaction));
        byte[] request = [(byte)(tx >> 8), (byte)tx, 0, 0, 0, 6, PlcSettings.ModbusUnitId,
            function, (byte)(address >> 8), (byte)address, (byte)(value >> 8), (byte)value];
        await stream.WriteAsync(request, ct).ConfigureAwait(false);
        var header = new byte[7];
        await stream.ReadExactlyAsync(header, ct).ConfigureAwait(false);
        var length = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(4));
        if (BinaryPrimitives.ReadUInt16BigEndian(header) != tx || header[2] != 0 || header[3] != 0 ||
            header[6] != PlcSettings.ModbusUnitId || length is < 2 or > 254)
            throw new IOException("Modbus事务号、协议号、站号或响应长度不匹配。");
        var pdu = new byte[length - 1];
        await stream.ReadExactlyAsync(pdu, ct).ConfigureAwait(false);
        if (pdu[0] == (function | 0x80)) throw new IOException($"Modbus异常响应，功能码={function}，异常码={(pdu.Length > 1 ? pdu[1] : -1)}。");
        if (pdu[0] != function) throw new IOException("Modbus响应功能码不匹配。");
        return pdu;
    }
}
