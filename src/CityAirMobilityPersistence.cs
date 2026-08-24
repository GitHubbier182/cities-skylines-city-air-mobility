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
        private const int Magic = 0x43414D46;
        private const int Version = 17;
        private static byte[] _pendingData;

        public override void OnLoadData()
        {
            base.OnLoadData();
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
        }

        public override void OnSaveData()
        {
            base.OnSaveData();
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
            byte[] payload = _pendingData;
            _pendingData = null;
            if (payload == null || payload.Length == 0)
                return false;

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
                        CityAirMobilitySettings.ReadPersistentState(reader);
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
                CityAirMobilitySettings.ResetForLevel();
                CityAirMobilityVehicleRules.ResetForLevel();
                Debug.LogWarning(
                    "[CityAirMobility] Flight-state payload was rejected;"
                    + " partial state was rolled back and CAM will not infer"
                    + " flight ownership from unverified native vehicle flags. "
                    + exception.Message);
                return false;
            }
        }

    }
}
