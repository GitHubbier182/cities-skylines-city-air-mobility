using System;

namespace CityAirMobility
{
    internal static class CityAirMobilityCapacity
    {
        public const int UShortIdDomainExclusive = ushort.MaxValue + 1;

        public static int GetUShortBufferLimit(long reportedSize, int bufferLength)
        {
            if (reportedSize <= 1 || bufferLength <= 1)
                return (int)Math.Max(0L, Math.Min(reportedSize, bufferLength));

            return (int)Math.Min(
                UShortIdDomainExclusive,
                Math.Min(reportedSize, bufferLength));
        }
    }
}
