using ChipSharp.Hardware;

namespace ChipSharp.Components;

/// <content>The chip's address.</content>
public partial struct W5500Core<TDevice>
{
    /// <inheritdoc cref="W5500.Address"/>
    public IpAddress Address => new(_chip.Read32(W5500Bus<TDevice>.Common, W5500Bus<TDevice>.SourceAddress));

    /// <inheritdoc cref="W5500.SubnetMask"/>
    public IpAddress SubnetMask => new(_chip.Read32(W5500Bus<TDevice>.Common, W5500Bus<TDevice>.SubnetMask));

    /// <inheritdoc cref="W5500.Gateway"/>
    public IpAddress Gateway => new(_chip.Read32(W5500Bus<TDevice>.Common, W5500Bus<TDevice>.GatewayAddress));

    /// <inheritdoc cref="W5500.NameServer"/>
    public readonly IpAddress NameServer => _nameServer;

    /// <inheritdoc cref="W5500.UseAddress"/>
    public bool UseAddress(IpAddress address, IpAddress subnetMask, IpAddress gateway, IpAddress nameServer = default)
    {
        if (address == IpAddress.None)
        {
            return Fail(NetError.Failed);
        }

        if (!IsOpen)
        {
            return Fail(NetError.NoNetwork);
        }

        EndSockets();
        _nameServer = nameServer;
        Place(address.Value, subnetMask.Value, gateway.Value);
        return Done();
    }

    /// <inheritdoc cref="W5500.Resolve"/>
    public IpAddress Resolve(string host, int timeoutMilliseconds = 10_000)
    {
        _error = NetError.Failed;
        if (timeoutMilliseconds <= 0 || !NetText.IsHost(host))
        {
            return IpAddress.None;
        }

        if (IpAddress.TryParse(host, out var address))
        {
            _error = NetError.None;
            return address;
        }

        _error = NetError.NotSupported;
        return IpAddress.None;
    }

    /// <summary>The chip's hardware address: its first two bytes, and the other four.</summary>
    private ushort MacStart => _chip.Read16(W5500Bus<TDevice>.Common, W5500Bus<TDevice>.HardwareAddress);

    private uint MacEnd => _chip.Read32(W5500Bus<TDevice>.Common, W5500Bus<TDevice>.HardwareAddress + 2);

    private void Place(uint address, uint mask, uint gateway)
    {
        _chip.Write32(W5500Bus<TDevice>.Common, W5500Bus<TDevice>.GatewayAddress, gateway);
        _chip.Write32(W5500Bus<TDevice>.Common, W5500Bus<TDevice>.SubnetMask, mask);
        _chip.Write32(W5500Bus<TDevice>.Common, W5500Bus<TDevice>.SourceAddress, address);
    }

    /// <summary>Ends every connection and every UDP socket: the program finds them so, and closes them. A listener's next Accept has it listen again.</summary>
    private void EndSockets()
    {
        for (byte i = 0; i < Count; i++)
        {
            if ((_sockets[i] & Kinds) != 0)
            {
                _chip.Command(Block(i), W5500Bus<TDevice>.CommandClose);
            }
        }
    }
}
