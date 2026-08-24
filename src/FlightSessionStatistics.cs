namespace CityAirMobility
{
    internal enum FlightSessionCategory : byte
    {
        Passenger,
        Ambulance,
        Police,
        Hearse,
        PrisonerTransport,
        CargoDrone
    }

    internal struct FlightSessionSnapshot
    {
        public long Passenger;
        public long Ambulance;
        public long Police;
        public long Hearse;
        public long PrisonerTransport;
        public long CargoDrone;

        public long Total
        {
            get
            {
                long total = Passenger;
                total = SaturatingAdd(total, Ambulance);
                total = SaturatingAdd(total, Police);
                total = SaturatingAdd(total, Hearse);
                total = SaturatingAdd(total, PrisonerTransport);
                return SaturatingAdd(total, CargoDrone);
            }
        }

        private static long SaturatingAdd(long left, long right)
        {
            return right > long.MaxValue - left
                ? long.MaxValue
                : left + right;
        }
    }

    internal struct ActiveFlightPopulationSnapshot
    {
        public int Passenger;
        public int Ambulance;
        public int Police;
        public int Hearse;
        public int PrisonerTransport;
        public int CargoSmall;
        public int CargoMedium;
        public int CargoLarge;
        public int Unclassified;
        public int AmbulancesInService;
        public int PoliceCarsInService;
        public int HearsesInService;
        public int PrisonerTransportInService;

        public int CargoTotal
        {
            get { return CargoSmall + CargoMedium + CargoLarge; }
        }

        public int Total
        {
            get
            {
                return Passenger + Ambulance + Police + Hearse
                       + PrisonerTransport + CargoTotal;
            }
        }
    }

    // Session-only observation. It never participates in eligibility,
    // movement, assignment, persistence or lifecycle decisions.
    internal static class FlightSessionStatistics
    {
        private static readonly object SyncRoot = new object();
        private static FlightSessionSnapshot _counts;
        private static object _sessionIdentity = new object();
        private static bool _populationSnapshotPending;

        public static void Reset()
        {
            lock (SyncRoot)
            {
                _counts = default(FlightSessionSnapshot);
                _sessionIdentity = new object();
                _populationSnapshotPending = false;
            }
        }

        public static void Record(FlightSessionCategory category)
        {
            lock (SyncRoot)
            {
                switch (category)
                {
                    case FlightSessionCategory.Passenger:
                        Increment(ref _counts.Passenger);
                        break;
                    case FlightSessionCategory.Ambulance:
                        Increment(ref _counts.Ambulance);
                        break;
                    case FlightSessionCategory.Police:
                        Increment(ref _counts.Police);
                        break;
                    case FlightSessionCategory.Hearse:
                        Increment(ref _counts.Hearse);
                        break;
                    case FlightSessionCategory.PrisonerTransport:
                        Increment(ref _counts.PrisonerTransport);
                        break;
                    case FlightSessionCategory.CargoDrone:
                        Increment(ref _counts.CargoDrone);
                        break;
                }
            }
        }

        public static FlightSessionSnapshot Capture()
        {
            lock (SyncRoot)
                return _counts;
        }

        public static bool TryBeginPopulationSnapshot(
            out object sessionIdentity)
        {
            lock (SyncRoot)
            {
                sessionIdentity = _sessionIdentity;
                if (_populationSnapshotPending)
                    return false;
                _populationSnapshotPending = true;
                return true;
            }
        }

        public static bool IsCurrentSession(object sessionIdentity)
        {
            lock (SyncRoot)
            {
                return object.ReferenceEquals(
                    _sessionIdentity,
                    sessionIdentity);
            }
        }

        public static void CompletePopulationSnapshot(
            object sessionIdentity)
        {
            lock (SyncRoot)
            {
                if (object.ReferenceEquals(_sessionIdentity, sessionIdentity))
                    _populationSnapshotPending = false;
            }
        }

        private static void Increment(ref long counter)
        {
            if (counter < long.MaxValue)
                counter++;
        }
    }
}
