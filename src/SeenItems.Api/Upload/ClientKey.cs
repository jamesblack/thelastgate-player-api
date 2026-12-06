using System.Net;
using System.Net.Sockets;

namespace SeenItems.Api.Upload;

// The rate limiter's partition key. One IPv6 subscriber usually holds a whole /64, so keying on the full
// address would let a client dodge the limit by rotating addresses.
public static class ClientKey
{
    public static IPAddress For(IPAddress? address)
    {
        if (address is null)
        {
            return IPAddress.None;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            return address.MapToIPv4();
        }

        if (address.AddressFamily != AddressFamily.InterNetworkV6)
        {
            return address;
        }

        var bytes = address.GetAddressBytes();
        Array.Clear(bytes, 8, 8);
        return new IPAddress(bytes);
    }
}
