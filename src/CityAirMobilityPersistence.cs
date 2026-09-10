using System;
using System.IO;
using ICities;
using UnityEngine;

namespace CityAirMobility
{
    public sealed class CityAirMobilitySerializableData :
        SerializableDataExtensionBase
    {
        private const string DataId =
            "ScratchyBald.CityAirMobility.FlightState";
        private const string SettingsDataId =
            "ScratchyBald.CityAirMobility.CitySettings";
        private const int Magic = 0x43414D46;
        private const int SettingsMagic = 0x43414D53;
        private const int Version = 19;
        private const int SettingsVersion = 1;
        private static byte[] _pendingData;
        private static byte[] _pendingSettingsData;
        private static string _citySession = "not-loaded";

        internal static void DiscardPendingState()
        {
            _pendingData = null;
            _pendingSettingsData = null;
            _citySession = "not-loaded";
        }

        public override void OnReleased()
        {
            DiscardPendingState();
            base.OnReleased();
        }

        private static void LogSettings(string operation, byte[] payload)
        {
            // Describe the exact payload written/read, not settings that a
            // concurrent UI edit may already have changed. Session IDs are
            // anonymous and transient; no city/player identity is logged.
            using (MemoryStream stream = new MemoryStream(payload, false))
            using (BinaryReader reader = new BinaryReader(stream))
            {
                reader.ReadInt32();
                reader.ReadInt32();
                string values = " passenger=" + reader.ReadBoolean()
                    + " ambulances=" + reader.ReadBoolean()
                    + " police=" + reader.ReadBoolean()
                    + " hearses=" + reader.ReadBoolean()
                    + " prisonerPreference=" + reader.ReadBoolean()
                    + " cargo=" + reader.ReadBoolean()
                    + " advancedLogs=" + reader.ReadBoolean()
                    + " cargoCap=" + reader.ReadInt32()
                    + " minimumDistance=" + reader.ReadInt32()
                    + " passengerShare=" + reader.ReadInt32();
                Debug.Log("[CityAirMobility] City settings " + operation
                    + " citySession=" + _citySession + values + ".");
            }
        }

        private static byte[] CaptureSettingsPayload()
        {
            using (MemoryStream stream = new MemoryStream())
            using (BinaryWriter writer = new BinaryWriter(stream))
            {
                writer.Write(SettingsMagic);
                writer.Write(SettingsVersion);
                CityAirMobilitySettings.WritePersistentState(writer);
                writer.Flush();
                return stream.ToArray();
            }
        }

        public override void OnLoadData()
        {
            base.OnLoadData();
            DiscardPendingState();
            _citySession = Guid.NewGuid().ToString("N");
            CityAirMobilitySettings.ResetForLevel();
            CityAirMobilityVehicleRules.ResetForLevel();
            try
            {
                _pendingData = serializableDataManager.LoadData(DataId);
            }
            catch (Exception exception)
            {
                _pendingData = null;
                Debug.LogWarning(
                    "[CityAirMobility] Flight-state payload could not be read;"
                    + " CAM will not infer flight ownership from unverified"
                    + " native vehicle flags. "
                    + exception.Message);
            }

            try
            {
                _pendingSettingsData =
                    serializableDataManager.LoadData(SettingsDataId);
            }
            catch (Exception exception)
            {
                _pendingSettingsData = null;
                Debug.LogWarning(
                    "[CityAirMobility] City-settings payload could not be"
                    + " read; CAM will try the legacy combined payload or"
                    + " use defaults. " + exception.Message);
            }
        }

        public override void OnSaveData()
        {
            base.OnSaveData();
            try
            {
                byte[] settingsPayload = CaptureSettingsPayload();
                serializableDataManager.SaveData(SettingsDataId, settingsPayload);
                LogSettings("saved", settingsPayload);
            }
            catch (Exception exception)
            {
                Debug.LogError(
                    "[CityAirMobility] City-settings payload could not be"
                    + " saved: " + exception);
            }

            try
            {
                using (MemoryStream stream = new MemoryStream())
                using (BinaryWriter writer = new BinaryWriter(stream))
                {
                    writer.Write(Magic);
                    writer.Write(Version);
                    FlyingCarFlightRegistry.WritePersistentState(
                        writer,
                        Version);
                    UniversalFlyingCarController.WritePersistentState(writer);
                    AmbulanceFlightController.WritePersistentState(
                        writer,
                        Version);
                    CargoDroneController.WritePersistentState(writer);
                    CityAirMobilitySettings.WritePersistentState(writer);
                    CityAirMobilityVehicleRules.WritePersistentState(writer);
                    writer.Flush();
                    serializableDataManager.SaveData(
                        DataId,
                        stream.ToArray());
                }
            }
            catch (Exception exception)
            {
                Debug.LogError(
                    "[CityAirMobility] Flight-state payload could not be saved: "
                    + exception);
            }
        }

        internal static bool RestorePendingState()
        {
            // Every activation is a replacement of the previous city's
            // settings, including when this city has no CAM payload at all.
            CityAirMobilitySettings.ResetForLevel();
            CityAirMobilityVehicleRules.ResetForLevel();
            bool settingsRestored = RestorePendingSettings();
            byte[] payload = _pendingData;
            _pendingData = null;
            if (payload == null || payload.Length == 0)
            {
                if (!settingsRestored)
                    LogSettings("defaults-no-record", CaptureSettingsPayload());
                return false;
            }

            try
            {
                using (MemoryStream stream =
                       new MemoryStream(payload, false))
                using (BinaryReader reader = new BinaryReader(stream))
                {
                    if (reader.ReadInt32() != Magic)
                        throw new InvalidDataException(
                            "The CAM flight-state signature was invalid.");
                    int version = reader.ReadInt32();
                    if (version < 1 || version > Version)
                        throw new InvalidDataException(
                            "Unsupported CAM flight-state version "
                            + version + ".");
                    int stagedFlights =
                        FlyingCarFlightRegistry.ReadPersistentState(
                            reader,
                            version);
                    int roadTokens =
                        UniversalFlyingCarController.ReadPersistentState(
                            reader,
                            version);
                    int ambulanceTokens = version >= 7
                        ? AmbulanceFlightController
                            .ReadPersistentState(reader, version)
                        : 0;
                    CargoDroneController.ReadPersistentState(reader);
                    if (version >= 16)
                    {
                        CityAirMobilitySettings.ReadPersistentState(
                            reader,
                            !settingsRestored);
                        CityAirMobilityVehicleRules.ReadPersistentState(reader);
                    }
                    if (stream.Position != stream.Length)
                    {
                        throw new InvalidDataException(
                            "The CAM flight-state payload had trailing data.");
                    }
                    FlyingCarFlightRegistry
                        .BeginPersistentBindingTransaction();
                    int flights =
                        FlyingCarFlightRegistry.BindStagedPersistentFlights();
                    int cargoTransactions = CargoDroneController
                        .PersistentRestoredTransactionCount;
                    Debug.Log(
                        "[CityAirMobility] Persisted flight state restored:"
                        + " version=" + version
                        + " flights=" + flights
                        + " stagedFlights=" + stagedFlights
                        + " roadJourneyTokens=" + roadTokens
                        + " ambulanceJourneyTokens="
                        + ambulanceTokens
                        + " cargoTransactions=" + cargoTransactions
                        + ".");
                    FlyingCarFlightRegistry
                        .CommitPersistentBindingTransaction();
                    CargoDroneController.CommitPersistentRehydration();
                    if (!settingsRestored)
                        LogSettings(version >= 16 ? "restored-legacy" : "defaults-legacy-without-settings",
                            CaptureSettingsPayload());
                    return true;
                }
            }
            catch (Exception exception)
            {
                FlyingCarFlightRegistry
                    .RollBackPersistentBindingTransaction();
                CargoDroneController.RollBackPersistentRehydration();
                FlyingCarFlightRegistry.DiscardPersistentLoadState();
                UniversalFlyingCarController.DiscardPersistentLoadState();
                AmbulanceFlightController.DiscardPersistentLoadState();
                CargoDroneController.DiscardPersistentLoadState();
                if (!settingsRestored)
                {
                    CityAirMobilitySettings.ResetForLevel();
                    LogSettings("defaults-rejected-payload", CaptureSettingsPayload());
                }
                CityAirMobilityVehicleRules.ResetForLevel();
                Debug.LogWarning(
                    "[CityAirMobility] Flight-state payload was rejected;"
                    + " partial state was rolled back and CAM will not infer"
                    + " flight ownership from unverified native vehicle flags. "
                    + exception.Message);
                return false;
            }
        }

        private static bool RestorePendingSettings()
        {
            byte[] payload = _pendingSettingsData;
            _pendingSettingsData = null;
            if (payload == null || payload.Length == 0)
                return false;

            try
            {
                using (MemoryStream stream =
                       new MemoryStream(payload, false))
                using (BinaryReader reader = new BinaryReader(stream))
                {
                    if (reader.ReadInt32() != SettingsMagic)
                        throw new InvalidDataException(
                            "The CAM city-settings signature was invalid.");
                    int version = reader.ReadInt32();
                    if (version != SettingsVersion)
                        throw new InvalidDataException(
                            "Unsupported CAM city-settings version "
                            + version + ".");
                    CityAirMobilitySettings.ReadPersistentState(reader);
                    if (stream.Position != stream.Length)
                    {
                        throw new InvalidDataException(
                            "The CAM city-settings payload had trailing data.");
                    }
                }

                Debug.Log(
                    "[CityAirMobility] Persisted city settings restored"
                    + " independently of flight state.");
                LogSettings("restored-independent", payload);
                return true;
            }
            catch (Exception exception)
            {
                CityAirMobilitySettings.ResetForLevel();
                Debug.LogWarning(
                    "[CityAirMobility] City-settings payload was rejected;"
                    + " CAM will try the legacy combined payload or use"
                    + " defaults. " + exception.Message);
                return false;
            }
        }

    }
}
