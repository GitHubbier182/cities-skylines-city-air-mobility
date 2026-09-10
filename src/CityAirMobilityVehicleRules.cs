using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace CityAirMobility
{
    internal sealed class CityAirMobilityVehicleEntry
    {
        public CityAirMobilityVehicleEntry(
            VehicleInfo info,
            string prefabName,
            string title,
            string assetId,
            bool ambulance,
            bool policeCar,
            bool hearse,
            bool prisonerTransport)
        {
            Info = info;
            PrefabName = prefabName ?? string.Empty;
            Title = title ?? string.Empty;
            AssetId = assetId ?? string.Empty;
            IsAmbulance = ambulance;
            IsPoliceCar = policeCar;
            IsHearse = hearse;
            IsPrisonerTransport = prisonerTransport;
        }

        public VehicleInfo Info { get; private set; }
        public string PrefabName { get; private set; }
        public string Title { get; private set; }
        public string AssetId { get; private set; }
        public bool IsAmbulance { get; private set; }
        public bool IsPoliceCar { get; private set; }
        public bool IsHearse { get; private set; }
        public bool IsPrisonerTransport { get; private set; }

        public string DisplayName
        {
            get
            {
                string name = string.IsNullOrEmpty(Title)
                    ? PrefabName
                    : Title;
                if (IsAmbulance)
                    return "Ambulance: " + name;
                if (IsHearse)
                    return "Hearse: " + name;
                if (IsPrisonerTransport)
                    return "Prisoner transport: " + name;
                return IsPoliceCar ? "Police: " + name : name;
            }
        }
    }

    internal struct CityAirMobilityVehicleRule
    {
        public bool AllowFlight;
        public bool ShowLiftPods;
    }

    internal static class CityAirMobilityVehicleRules
    {
        private const int AllowFlightFlag = 1;
        private const int ShowLiftPodsFlag = 2;
        private const int DefaultFlags =
            AllowFlightFlag | ShowLiftPodsFlag;

        private static readonly object SyncRoot = new object();
        private static readonly Dictionary<string, CityAirMobilityVehicleRule>
            Rules = new Dictionary<string, CityAirMobilityVehicleRule>(
                StringComparer.Ordinal);
        private static readonly List<CityAirMobilityVehicleEntry> Entries =
            new List<CityAirMobilityVehicleEntry>();

        public static void RebuildCatalog()
        {
            List<CityAirMobilityVehicleEntry> entries =
                new List<CityAirMobilityVehicleEntry>();
            Dictionary<string, CityAirMobilityVehicleRule> rules =
                new Dictionary<string, CityAirMobilityVehicleRule>(
                    StringComparer.Ordinal);

            int loadedCount = PrefabCollection<VehicleInfo>.LoadedCount();
            for (uint index = 0; index < loadedCount; index++)
            {
                VehicleInfo info =
                    PrefabCollection<VehicleInfo>.GetLoaded(index);
                if (!IsManagedPrefab(info))
                    continue;

                string prefabName = info.name ?? string.Empty;
                if (prefabName.Length == 0 || rules.ContainsKey(prefabName))
                    continue;

                rules.Add(prefabName, LoadRule(prefabName));
                entries.Add(new CityAirMobilityVehicleEntry(
                    info,
                    prefabName,
                    SafeTitle(info),
                    ExtractAssetId(prefabName),
                    info.m_vehicleAI is AmbulanceAI,
                    info.m_vehicleAI is PoliceCarAI
                    && !IsPrisonerTransport(info),
                    info.m_vehicleAI is HearseAI,
                    IsPrisonerTransport(info)));
            }

            entries.Sort(CompareEntries);
            lock (SyncRoot)
            {
                // Keep saved rules for temporarily unloaded assets, and do
                // not overwrite a UI edit made while the catalog was built.
                foreach (KeyValuePair<string, CityAirMobilityVehicleRule> pair
                         in rules)
                {
                    if (!Rules.ContainsKey(pair.Key))
                        Rules.Add(pair.Key, pair.Value);
                }

                Entries.Clear();
                Entries.AddRange(entries);
            }

            Debug.Log("[CityAirMobility] Vehicle flight-rule catalog rebuilt"
                      + " candidates=" + entries.Count
                      + " groundOnly=" + CountGroundOnly(entries, rules)
                      + " podsHidden=" + CountPodsHidden(entries, rules)
                      + ".");
        }

        public static IList<CityAirMobilityVehicleEntry> GetEntries()
        {
            lock (SyncRoot)
            {
                return new List<CityAirMobilityVehicleEntry>(Entries)
                    .AsReadOnly();
            }
        }

        public static CityAirMobilityVehicleRule GetRule(VehicleInfo info)
        {
            if (info == null || string.IsNullOrEmpty(info.name))
                return DefaultRule();

            lock (SyncRoot)
            {
                CityAirMobilityVehicleRule rule;
                if (Rules.TryGetValue(info.name, out rule))
                    return rule;
            }

            return LoadRule(info.name);
        }

        public static bool MayFly(VehicleInfo info)
        {
            return GetRule(info).AllowFlight;
        }

        public static bool ShouldShowLiftPods(VehicleInfo info)
        {
            return GetRule(info).ShowLiftPods;
        }

        public static void SetRule(
            CityAirMobilityVehicleEntry entry,
            bool allowFlight,
            bool showLiftPods)
        {
            if (entry == null || string.IsNullOrEmpty(entry.PrefabName))
                return;

            CityAirMobilityVehicleRule rule =
                new CityAirMobilityVehicleRule
                {
                    AllowFlight = allowFlight,
                    ShowLiftPods = showLiftPods
                };
            lock (SyncRoot)
                Rules[entry.PrefabName] = rule;
        }

        public static void ResetForLevel()
        {
            lock (SyncRoot)
            {
                Rules.Clear();
                Entries.Clear();
            }
        }

        public static void WritePersistentState(BinaryWriter writer)
        {
            lock (SyncRoot)
            {
                int count = 0;
                foreach (KeyValuePair<string, CityAirMobilityVehicleRule> pair
                         in Rules)
                {
                    if (!IsDefault(pair.Value))
                        count++;
                }

                writer.Write(count);
                foreach (KeyValuePair<string, CityAirMobilityVehicleRule> pair
                         in Rules)
                {
                    if (IsDefault(pair.Value))
                        continue;
                    writer.Write(pair.Key);
                    writer.Write((byte)GetFlags(pair.Value));
                }
            }
        }

        public static void ReadPersistentState(BinaryReader reader)
        {
            int count = reader.ReadInt32();
            if (count < 0 || count > 65536)
                throw new InvalidDataException(
                    "The CAM vehicle-rule count was invalid: " + count + ".");

            lock (SyncRoot)
            {
                for (int index = 0; index < count; index++)
                {
                    string prefabName = reader.ReadString();
                    int flags = reader.ReadByte();
                    if (string.IsNullOrEmpty(prefabName)
                        || prefabName.Length > 1024
                        || (flags & ~DefaultFlags) != 0)
                    {
                        throw new InvalidDataException(
                            "A CAM vehicle rule was invalid.");
                    }

                    Rules[prefabName] = new CityAirMobilityVehicleRule
                    {
                        AllowFlight = (flags & AllowFlightFlag) != 0,
                        ShowLiftPods = (flags & ShowLiftPodsFlag) != 0
                    };
                }
            }
        }

        public static int CountGroundOnly()
        {
            lock (SyncRoot)
                return CountGroundOnly(Entries, Rules);
        }

        public static int CountPodsHidden()
        {
            lock (SyncRoot)
                return CountPodsHidden(Entries, Rules);
        }

        public static bool IsManagedPrefab(VehicleInfo info)
        {
            if (info == null
                || info.m_vehicleAI == null
                || (info.m_vehicleType & VehicleInfo.VehicleType.Car) == 0)
            {
                return false;
            }

            if (info.m_vehicleAI is AmbulanceAI
                || info.m_vehicleAI is HearseAI)
                return true;
            if (info.m_vehicleAI is PoliceCarAI)
            {
                return !IsPrisonerTransport(info)
                       || CityAirMobilityFeatures.AfterDarkAvailable;
            }

            return info.m_vehicleAI is PassengerCarAI
                   && !UniversalFlyingCarController.IsMotorcycle(info);
        }

        public static bool IsPrisonerTransport(VehicleInfo info)
        {
            return info != null
                   && info.m_vehicleAI is PoliceCarAI
                   && info.m_class != null
                   && info.m_class.m_level >= ItemClass.Level.Level4;
        }

        private static CityAirMobilityVehicleRule LoadRule(
            string prefabName)
        {
            lock (SyncRoot)
            {
                CityAirMobilityVehicleRule rule;
                if (Rules.TryGetValue(prefabName, out rule))
                    return rule;
            }
            return DefaultRule();
        }

        private static CityAirMobilityVehicleRule DefaultRule()
        {
            return new CityAirMobilityVehicleRule
            {
                AllowFlight = true,
                ShowLiftPods = true
            };
        }

        private static int GetFlags(CityAirMobilityVehicleRule rule)
        {
            return (rule.AllowFlight ? AllowFlightFlag : 0)
                   | (rule.ShowLiftPods ? ShowLiftPodsFlag : 0);
        }

        private static bool IsDefault(CityAirMobilityVehicleRule rule)
        {
            return GetFlags(rule) == DefaultFlags;
        }

        private static string SafeTitle(VehicleInfo info)
        {
            try
            {
                return info.GetUncheckedLocalizedTitle();
            }
            catch
            {
                return string.Empty;
            }
        }

        private static string ExtractAssetId(string prefabName)
        {
            if (string.IsNullOrEmpty(prefabName))
                return string.Empty;

            string name = prefabName.Trim();
            int digitCount = 0;
            while (digitCount < name.Length
                   && char.IsDigit(name[digitCount]))
            {
                digitCount++;
            }

            if (digitCount >= 6)
                return name.Substring(0, digitCount);

            int separator = name.IndexOf('.');
            if (separator <= 0)
                separator = name.IndexOf('_');
            if (separator > 0
                && IsAllDigits(name.Substring(0, separator)))
            {
                return name.Substring(0, separator);
            }
            return string.Empty;
        }

        private static bool IsAllDigits(string value)
        {
            if (string.IsNullOrEmpty(value))
                return false;
            for (int i = 0; i < value.Length; i++)
            {
                if (!char.IsDigit(value[i]))
                    return false;
            }
            return true;
        }

        private static int CompareEntries(
            CityAirMobilityVehicleEntry left,
            CityAirMobilityVehicleEntry right)
        {
            if (left == null)
                return right == null ? 0 : 1;
            if (right == null)
                return -1;

            int display = string.Compare(
                left.DisplayName,
                right.DisplayName,
                StringComparison.OrdinalIgnoreCase);
            if (display != 0)
                return display;
            return string.Compare(
                left.PrefabName,
                right.PrefabName,
                StringComparison.Ordinal);
        }

        private static int CountGroundOnly(
            IList<CityAirMobilityVehicleEntry> entries,
            IDictionary<string, CityAirMobilityVehicleRule> rules)
        {
            int count = 0;
            for (int i = 0; i < entries.Count; i++)
            {
                CityAirMobilityVehicleEntry entry = entries[i];
                CityAirMobilityVehicleRule rule;
                if (entry != null
                    && rules.TryGetValue(entry.PrefabName, out rule)
                    && !rule.AllowFlight)
                {
                    count++;
                }
            }
            return count;
        }

        private static int CountPodsHidden(
            IList<CityAirMobilityVehicleEntry> entries,
            IDictionary<string, CityAirMobilityVehicleRule> rules)
        {
            int count = 0;
            for (int i = 0; i < entries.Count; i++)
            {
                CityAirMobilityVehicleEntry entry = entries[i];
                CityAirMobilityVehicleRule rule;
                if (entry != null
                    && rules.TryGetValue(entry.PrefabName, out rule)
                    && !rule.ShowLiftPods)
                {
                    count++;
                }
            }
            return count;
        }
    }
}
