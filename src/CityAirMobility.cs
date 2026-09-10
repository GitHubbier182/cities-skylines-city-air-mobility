using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using ColossalFramework;
using ColossalFramework.Math;
using HarmonyLib;
using ICities;
using UnityEngine;

namespace CityAirMobility
{
    public static class CityAirMobilityCompatibilityApi
    {
        public const int VwrEligibilityApiVersion = 1;
    }

    internal static class VehicleWealthizerEligibilityBridge
    {
        private const string EligibilityTypeName =
            "VehicleWealthizerRevisited.CityAirMobilityEligibilityApi, VehicleWealthizerRevisited";

        private static MethodInfo _eligibilityMethod;
        private static bool _probed;
        private static bool _failureLogged;

        public static bool MayCitizenFly(uint citizenId)
        {
            EnsureProbed();
            if (_eligibilityMethod == null)
                return true;

            try
            {
                object result = _eligibilityMethod.Invoke(
                    null,
                    new object[] { citizenId });
                return result is bool && (bool)result;
            }
            catch (Exception exception)
            {
                if (!_failureLogged)
                {
                    _failureLogged = true;
                    Debug.Log(
                        "[CityAirMobility] VWR flying-eligibility integration failed open"
                        + " and will stay quiet: "
                        + exception.GetType().Name
                        + ": "
                        + exception.Message);
                }
                return true;
            }
        }

        public static void Reset()
        {
            _eligibilityMethod = null;
            _probed = false;
            _failureLogged = false;
        }

        private static void EnsureProbed()
        {
            if (_probed)
                return;

            _probed = true;
            try
            {
                Type apiType = Type.GetType(EligibilityTypeName, false);
                if (apiType == null)
                    return;

                FieldInfo versionField = apiType.GetField(
                    "ApiVersion",
                    BindingFlags.Public | BindingFlags.Static);
                if (versionField == null
                    || versionField.FieldType != typeof(int)
                    || (int)versionField.GetValue(null)
                       != CityAirMobilityCompatibilityApi.VwrEligibilityApiVersion)
                {
                    return;
                }

                MethodInfo method = apiType.GetMethod(
                    "IsCitizenAllowedToFly",
                    BindingFlags.Public | BindingFlags.Static,
                    null,
                    new[] { typeof(uint) },
                    null);
                if (method == null || method.ReturnType != typeof(bool))
                    return;

                _eligibilityMethod = method;
                Debug.Log(
                    "[CityAirMobility] Vehicle Wealthizer Revisited"
                    + " flying-eligibility API v"
                    + CityAirMobilityCompatibilityApi.VwrEligibilityApiVersion
                    + " connected.");
            }
            catch
            {
                _eligibilityMethod = null;
            }
        }
    }

    internal static class CityAirMobilityHarmony
    {
        private const string HarmonyId = "ScratchyBald.CityAirMobility";
        private static Harmony _harmony;
        private static bool _patched;
        private static bool _renderConfirmed;
        private static bool _cargoRenderConfirmed;

        public static bool Apply()
        {
            if (_patched)
                return true;

            try
            {
                _harmony = new Harmony(HarmonyId);
                PatchRequired(
                    GetMethod(
                        typeof(PassengerCarAI),
                        "SimulationStep",
                        typeof(ushort),
                        typeof(Vehicle).MakeByRefType(),
                        typeof(Vector3)),
                    "PassengerCarSimulationStepPrefix");
                PatchRequired(
                    GetMethod(
                        typeof(AmbulanceAI),
                        "SimulationStep",
                        typeof(ushort),
                        typeof(Vehicle).MakeByRefType(),
                        typeof(Vector3)),
                    "AmbulanceSimulationStepPrefix");
                PatchPostfixRequired(
                    GetMethod(
                        typeof(AmbulanceAI),
                        "SimulationStep",
                        typeof(ushort),
                        typeof(Vehicle).MakeByRefType(),
                        typeof(Vector3)),
                    "AmbulanceSimulationStepPostfix");
                PatchPostfixRequired(
                    GetMethod(
                        typeof(AmbulanceAI),
                        "StartPathFind",
                        typeof(ushort),
                        typeof(Vehicle).MakeByRefType()),
                    "AmbulanceStartPathFindPostfix");
                PatchRequired(
                    GetMethod(
                        typeof(HearseAI),
                        "SimulationStep",
                        typeof(ushort),
                        typeof(Vehicle).MakeByRefType(),
                        typeof(Vector3)),
                    "HearseSimulationStepPrefix");
                PatchPostfixRequired(
                    GetMethod(
                        typeof(HearseAI),
                        "SimulationStep",
                        typeof(ushort),
                        typeof(Vehicle).MakeByRefType(),
                        typeof(Vector3)),
                    "HearseSimulationStepPostfix");
                PatchPostfixRequired(
                    GetMethod(
                        typeof(HearseAI),
                        "StartPathFind",
                        typeof(ushort),
                        typeof(Vehicle).MakeByRefType()),
                    "HearseStartPathFindPostfix");
                PatchRequired(
                    GetMethod(
                        typeof(PoliceCarAI),
                        "SimulationStep",
                        typeof(ushort),
                        typeof(Vehicle).MakeByRefType(),
                        typeof(Vector3)),
                    "PoliceCarSimulationStepPrefix");
                PatchRequired(
                    GetMethod(
                        typeof(CargoTruckAI),
                        "SimulationStep",
                        typeof(ushort),
                        typeof(Vehicle).MakeByRefType(),
                        typeof(Vector3)),
                    "CargoTruckSimulationStepPrefix");
                PatchRequired(
                    GetMethod(
                        typeof(CarAI),
                        "FrameDataUpdated",
                        typeof(ushort),
                        typeof(Vehicle).MakeByRefType(),
                        typeof(Vehicle.Frame).MakeByRefType()),
                    "CarFrameDataUpdatedPrefix");
                PatchRequired(
                    GetMethod(
                        typeof(PassengerCarAI),
                        "ReleaseVehicle",
                        typeof(ushort),
                        typeof(Vehicle).MakeByRefType()),
                    "PassengerCarReleaseVehiclePrefix");
                PatchRequired(
                    GetMethod(
                        typeof(AmbulanceAI),
                        "ReleaseVehicle",
                        typeof(ushort),
                        typeof(Vehicle).MakeByRefType()),
                    "AmbulanceReleaseVehiclePrefix");
                PatchRequired(
                    GetMethod(
                        typeof(HearseAI),
                        "ReleaseVehicle",
                        typeof(ushort),
                        typeof(Vehicle).MakeByRefType()),
                    "HearseReleaseVehiclePrefix");
                PatchRequired(
                    GetMethod(
                        typeof(PoliceCarAI),
                        "ReleaseVehicle",
                        typeof(ushort),
                        typeof(Vehicle).MakeByRefType()),
                    "PoliceCarReleaseVehiclePrefix");
                PatchRequired(
                    GetMethod(
                        typeof(CargoTruckAI),
                        "ReleaseVehicle",
                        typeof(ushort),
                        typeof(Vehicle).MakeByRefType()),
                    "CargoTruckReleaseVehiclePrefix");
                PatchRequired(
                    GetMethod(
                        typeof(TransferManager),
                        "StartTransfer",
                        typeof(TransferManager.TransferReason),
                        typeof(TransferManager.TransferOffer),
                        typeof(TransferManager.TransferOffer),
                        typeof(int)),
                    "TransferManagerStartTransferPrefix");
                PatchPostfixRequired(
                    GetMethod(
                        typeof(TransferManager),
                        "StartTransfer",
                        typeof(TransferManager.TransferReason),
                        typeof(TransferManager.TransferOffer),
                        typeof(TransferManager.TransferOffer),
                        typeof(int)),
                    "TransferManagerStartTransferPostfix");
                PatchFinalizerRequired(
                    GetMethod(
                        typeof(TransferManager),
                        "StartTransfer",
                        typeof(TransferManager.TransferReason),
                        typeof(TransferManager.TransferOffer),
                        typeof(TransferManager.TransferOffer),
                        typeof(int)),
                    "TransferManagerStartTransferFinalizer");
                bool transferManagerCePatched =
                    PatchTransferManagerCeIfAvailable();
                PatchRequired(
                    GetMethod(
                        typeof(VehicleManager),
                        "CreateVehicle",
                        typeof(ushort).MakeByRefType(),
                        typeof(Randomizer).MakeByRefType(),
                        typeof(VehicleInfo),
                        typeof(Vector3),
                        typeof(TransferManager.TransferReason),
                        typeof(bool),
                        typeof(bool)),
                    "VehicleManagerCreateVehiclePrefix");
                PatchRequired(
                    GetMethod(
                        typeof(VehicleAI),
                        "CalculateBodyMatrix",
                        typeof(Vehicle.Flags),
                        typeof(Vector3).MakeByRefType(),
                        typeof(Quaternion).MakeByRefType(),
                        typeof(Vector3).MakeByRefType(),
                        typeof(Vector3).MakeByRefType()),
                    "VehicleCalculateBodyMatrixPrefix");
                PatchPostfixRequired(
                    GetMethod(
                        typeof(VehicleAI),
                        "RenderExtraStuff",
                        typeof(ushort),
                        typeof(Vehicle).MakeByRefType(),
                        typeof(RenderManager.CameraInfo),
                        typeof(InstanceID),
                        typeof(Vector3),
                        typeof(Quaternion),
                        typeof(Vector4),
                        typeof(Vector4),
                        typeof(Vector3),
                        typeof(Vector3),
                        typeof(bool),
                        typeof(bool)),
                    "VehicleRenderExtraStuffPostfix");
                _patched = true;
                _renderConfirmed = false;
                _cargoRenderConfirmed = false;
                Debug.Log("[CityAirMobility] Harmony applied to thirteen lifecycle"
                          + " and two render boundaries"
                          + (transferManagerCePatched
                              ? " plus the approved Transfer Manager CE"
                                + " dispatch-context boundary"
                              : "")
                          + ".");
                return true;
            }
            catch (Exception exception)
            {
                Unpatch();
                Debug.LogError("[CityAirMobility] Harmony application failed: " + exception);
                return false;
            }
        }

        public static void Unpatch()
        {
            if (_harmony != null)
            {
                try
                {
                    _harmony.UnpatchAll(HarmonyId);
                }
                catch (Exception exception)
                {
                    Debug.LogError("[CityAirMobility] Harmony removal failed: " + exception);
                }
            }
            _harmony = null;
            _patched = false;
            _renderConfirmed = false;
            _cargoRenderConfirmed = false;
        }

        private static void PatchRequired(MethodBase target, string prefixName)
        {
            MethodInfo prefix = typeof(CityAirMobilityHarmony).GetMethod(
                prefixName,
                BindingFlags.Static | BindingFlags.NonPublic);
            if (target == null || prefix == null)
                throw new MissingMethodException("Required flight boundary unavailable: " + prefixName);

            HarmonyMethod harmonyPrefix = new HarmonyMethod(prefix);
            harmonyPrefix.priority = Priority.First;
            _harmony.Patch(target, prefix: harmonyPrefix);
        }

        private static void PatchPostfixRequired(MethodBase target, string postfixName)
        {
            MethodInfo postfix = typeof(CityAirMobilityHarmony).GetMethod(
                postfixName,
                BindingFlags.Static | BindingFlags.NonPublic);
            if (target == null || postfix == null)
                throw new MissingMethodException("Required flight boundary unavailable: " + postfixName);

            _harmony.Patch(target, postfix: new HarmonyMethod(postfix));
        }

        private static void PatchFinalizerRequired(
            MethodBase target,
            string finalizerName)
        {
            MethodInfo finalizer = typeof(CityAirMobilityHarmony).GetMethod(
                finalizerName,
                BindingFlags.Static | BindingFlags.NonPublic);
            if (target == null || finalizer == null)
            {
                throw new MissingMethodException(
                    "Required flight boundary unavailable: "
                    + finalizerName);
            }

            _harmony.Patch(target, finalizer: new HarmonyMethod(finalizer));
        }

        private static bool PatchTransferManagerCeIfAvailable()
        {
            Assembly transferManagerCeAssembly = null;
            Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < assemblies.Length; i++)
            {
                AssemblyName name;
                try
                {
                    name = assemblies[i].GetName();
                }
                catch
                {
                    continue;
                }

                if (name != null
                    && string.Equals(
                        name.Name,
                        "TransferManagerCE",
                        StringComparison.OrdinalIgnoreCase))
                {
                    transferManagerCeAssembly = assemblies[i];
                    break;
                }
            }

            if (transferManagerCeAssembly == null)
                return false;

            Type handlerType = transferManagerCeAssembly.GetType(
                "TransferManagerCore.TransferHandler",
                false);
            MethodInfo target = handlerType == null
                ? null
                : handlerType.GetMethod(
                    "StartTransfer",
                    BindingFlags.Static
                    | BindingFlags.Public
                    | BindingFlags.NonPublic,
                    null,
                    new[]
                    {
                        typeof(Building[]),
                        typeof(Vehicle[]),
                        typeof(Citizen[]),
                        typeof(DistrictPark[]),
                        typeof(TransferManager.TransferReason),
                        typeof(TransferManager.TransferOffer),
                        typeof(TransferManager.TransferOffer),
                        typeof(int)
                    },
                    null);
            MethodInfo prefix = typeof(CityAirMobilityHarmony).GetMethod(
                "TransferManagerCeStartTransferPrefix",
                BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo postfix = typeof(CityAirMobilityHarmony).GetMethod(
                "TransferManagerCeStartTransferPostfix",
                BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo finalizer = typeof(CityAirMobilityHarmony).GetMethod(
                "TransferManagerCeStartTransferFinalizer",
                BindingFlags.Static | BindingFlags.NonPublic);
            if (target == null
                || prefix == null
                || postfix == null
                || finalizer == null)
            {
                Debug.LogWarning("[CityAirMobility] Transfer Manager CE is active"
                                 + " but its approved dispatch-context boundary"
                                 + " was unavailable; TMCE remains untouched and"
                                 + " cargo-drone creation is disabled for its"
                                 + " custom matches.");
                return false;
            }

            HarmonyMethod harmonyPrefix = new HarmonyMethod(prefix);
            harmonyPrefix.priority = Priority.First;
            _harmony.Patch(
                target,
                prefix: harmonyPrefix,
                postfix: new HarmonyMethod(postfix),
                finalizer: new HarmonyMethod(finalizer));
            Debug.Log("[CityAirMobility] Transfer Manager CE dispatch-context"
                      + " compatibility applied to "
                      + target.DeclaringType.FullName
                      + "." + target.Name + ".");
            return true;
        }

        private static MethodInfo GetMethod(Type type, string name, params Type[] signature)
        {
            return type.GetMethod(
                name,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                signature,
                null);
        }

        private static bool PassengerCarSimulationStepPrefix(
            PassengerCarAI __instance,
            ushort vehicleID,
            ref Vehicle data,
            Vector3 physicsLodRefPos)
        {
            return !UniversalFlyingCarController.RunManagedSimulation(
                __instance,
                vehicleID,
                ref data,
                physicsLodRefPos);
        }

        private static bool AmbulanceSimulationStepPrefix(
            AmbulanceAI __instance,
            ushort vehicleID,
            ref Vehicle data,
            Vector3 physicsLodRefPos)
        {
            ServiceFlightLifecycleDiagnostics
                .ContainFailedReturnPathBeforeNativeSimulation(
                    vehicleID,
                    ref data,
                    ServiceFlightCategory.Ambulance);
            AmbulanceFlightController
                .TryAdoptRetainedReturnWhenReady(
                    vehicleID,
                    ref data);
            return !AmbulanceFlightController.RunManagedSimulation(
                __instance,
                vehicleID,
                ref data,
                physicsLodRefPos);
        }

        private static void AmbulanceSimulationStepPostfix(
            ushort vehicleID,
            ref Vehicle data)
        {
            ServiceFlightLifecycleDiagnostics.ObserveNativeSimulation(
                vehicleID,
                ref data,
                ServiceFlightCategory.Ambulance);
            if (AmbulanceFlightController
                    .TryAdoptRetainedReturnWhenReady(
                        vehicleID,
                        ref data))
            {
                return;
            }
            AmbulanceFlightController.TryAdoptReadyJourney(
                vehicleID,
                ref data);
        }

        private static void AmbulanceStartPathFindPostfix(
            ushort vehicleID,
            ref Vehicle vehicleData,
            ref bool __result)
        {
            if (!__result
                && AmbulanceFlightController
                    .RetainAfterRejectedNativePathStart(
                        vehicleID,
                        ref vehicleData))
            {
                __result = true;
            }
        }

        private static bool HearseSimulationStepPrefix(
            HearseAI __instance,
            ushort vehicleID,
            ref Vehicle data,
            Vector3 physicsLodRefPos)
        {
            ServiceFlightLifecycleDiagnostics
                .ContainFailedReturnPathBeforeNativeSimulation(
                    vehicleID,
                    ref data,
                    ServiceFlightCategory.Hearse);
            UniversalFlyingCarController
                .TryAdoptRetainedHearseReturnWhenReady(
                    vehicleID,
                    ref data);
            return !UniversalFlyingCarController.RunManagedSimulation(
                __instance,
                vehicleID,
                ref data,
                physicsLodRefPos);
        }

        private static void HearseSimulationStepPostfix(
            ushort vehicleID,
            ref Vehicle data)
        {
            ServiceFlightLifecycleDiagnostics.ObserveNativeSimulation(
                vehicleID,
                ref data,
                ServiceFlightCategory.Hearse);
            if (UniversalFlyingCarController
                    .TryAdoptRetainedHearseReturnWhenReady(
                        vehicleID,
                        ref data))
            {
                return;
            }
            UniversalFlyingCarController.TryAdoptReadyHearseJourney(
                vehicleID,
                ref data);
        }

        private static void HearseStartPathFindPostfix(
            ushort vehicleID,
            ref Vehicle vehicleData,
            ref bool __result)
        {
            if (!__result
                && UniversalFlyingCarController
                    .RetainHearseAfterRejectedNativePathStart(
                        vehicleID,
                        ref vehicleData))
            {
                __result = true;
            }
        }

        private static bool PoliceCarSimulationStepPrefix(
            PoliceCarAI __instance,
            ushort vehicleID,
            ref Vehicle data,
            Vector3 physicsLodRefPos)
        {
            return !UniversalFlyingCarController.RunManagedSimulation(
                __instance,
                vehicleID,
                ref data,
                physicsLodRefPos);
        }

        private static bool CargoTruckSimulationStepPrefix(
            CargoTruckAI __instance,
            ushort vehicleID,
            ref Vehicle data,
            Vector3 physicsLodRefPos)
        {
            return !CargoDroneController.RunManagedSimulation(
                __instance,
                vehicleID,
                ref data,
                physicsLodRefPos);
        }

        private static bool CarFrameDataUpdatedPrefix(
            ushort vehicleID,
            ref Vehicle vehicleData,
            ref Vehicle.Frame frameData)
        {
            if (vehicleData.Info != null
                && vehicleData.Info.m_vehicleAI is AmbulanceAI)
            {
                return !AmbulanceFlightController.UpdateManagedFrame(
                    vehicleID,
                    ref vehicleData,
                    ref frameData);
            }
            if (CargoDronePrefab.IsDedicated(vehicleData.Info))
            {
                return !CargoDroneController.UpdateManagedFrame(
                    vehicleID,
                    ref vehicleData,
                    ref frameData);
            }
            return !UniversalFlyingCarController.UpdateManagedFrame(
                vehicleID,
                ref vehicleData,
                ref frameData);
        }

        private static void PassengerCarReleaseVehiclePrefix(
            ushort vehicleID,
            ref Vehicle data)
        {
            UniversalFlyingCarController.ReleaseVehicle(vehicleID);
        }

        private static void AmbulanceReleaseVehiclePrefix(
            ushort vehicleID,
            ref Vehicle data)
        {
            AmbulanceFlightController.ReleaseVehicle(
                vehicleID,
                ref data);
        }

        private static void HearseReleaseVehiclePrefix(
            ushort vehicleID,
            ref Vehicle data)
        {
            ServiceFlightLifecycleDiagnostics.ObserveNativeRelease(
                vehicleID,
                ref data,
                ServiceFlightCategory.Hearse);
            UniversalFlyingCarController.ReleaseVehicle(vehicleID);
        }

        private static void PoliceCarReleaseVehiclePrefix(
            ushort vehicleID,
            ref Vehicle data)
        {
            UniversalFlyingCarController.ReleaseVehicle(vehicleID);
        }

        private static void CargoTruckReleaseVehiclePrefix(
            ushort vehicleID,
            ref Vehicle data)
        {
            if (CargoDronePrefab.IsDedicated(data.Info))
                CargoDroneController.ReleaseVehicle(vehicleID);
        }

        private static void VehicleManagerCreateVehiclePrefix(
            ref VehicleInfo info,
            ref Vector3 position,
            TransferManager.TransferReason type)
        {
            info = CargoDronePrefab.SelectForCargoCreation(
                info,
                position,
                type);
        }

        private static void TransferManagerStartTransferPrefix(
            TransferManager.TransferReason material,
            TransferManager.TransferOffer offerOut,
            TransferManager.TransferOffer offerIn,
            int delta,
            out CargoDroneDispatchScope __state)
        {
            __state = CargoDroneDispatchContext.Begin(
                material,
                offerOut,
                offerIn,
                delta);
        }

        private static void TransferManagerStartTransferPostfix(
            CargoDroneDispatchScope __state)
        {
            CargoDroneDispatchContext.End(__state);
        }

        private static Exception TransferManagerStartTransferFinalizer(
            CargoDroneDispatchScope __state,
            Exception __exception)
        {
            CargoDroneDispatchContext.End(__state);
            return __exception;
        }

        private static void TransferManagerCeStartTransferPrefix(
            TransferManager.TransferReason __4,
            TransferManager.TransferOffer __5,
            TransferManager.TransferOffer __6,
            int __7,
            out CargoDroneDispatchScope __state)
        {
            __state = CargoDroneDispatchContext.Begin(
                __4,
                __5,
                __6,
                __7);
        }

        private static void TransferManagerCeStartTransferPostfix(
            CargoDroneDispatchScope __state)
        {
            CargoDroneDispatchContext.End(__state);
        }

        private static Exception TransferManagerCeStartTransferFinalizer(
            CargoDroneDispatchScope __state,
            Exception __exception)
        {
            CargoDroneDispatchContext.End(__state);
            return __exception;
        }

        private static bool VehicleCalculateBodyMatrixPrefix(
            VehicleAI __instance,
            Vehicle.Flags flags,
            ref Vector3 position,
            ref Quaternion rotation,
            ref Vector3 scale,
            ref Vector3 swayPosition,
            ref Matrix4x4 __result)
        {
            if (__instance is CargoDroneAI)
            {
                __result = Matrix4x4.TRS(
                    position,
                    UniversalFlyingCarController.VisualBankRotation(rotation),
                    Vector3.zero);
                return false;
            }

            const Vehicle.Flags flightFlags = Vehicle.Flags.TakingOff
                                              | Vehicle.Flags.Flying
                                              | Vehicle.Flags.Landing;
            if (!(__instance is PassengerCarAI)
                && !(__instance is AmbulanceAI)
                && !(__instance is HearseAI)
                && !(__instance is PoliceCarAI))
            {
                return true;
            }
            if ((flags & flightFlags) == 0)
                return true;

            __result = UniversalFlyingCarController.CalculateAirBodyMatrix(
                flags,
                ref position,
                ref rotation,
                ref scale,
                ref swayPosition);
            return false;
        }

        private static void VehicleRenderExtraStuffPostfix(
            VehicleAI __instance,
            ushort vehicleID,
            ref Vehicle data,
            RenderManager.CameraInfo cameraInfo,
            Vector3 position,
            Quaternion rotation,
            Vector3 scale)
        {
            bool dedicatedCargoDrone = __instance is CargoDroneAI;
            FlyingCarFlight observedFlight;
            bool hasFlight = FlyingCarFlightRegistry.TryObserve(
                vehicleID, ref data, out observedFlight);
            if (!dedicatedCargoDrone && !hasFlight)
                return;

            FlightDiscontinuityDiagnostics.ObserveRenderedPosition(
                vehicleID,
                ref data,
                position);

            bool cargoDrone =
                dedicatedCargoDrone
                || (hasFlight && observedFlight.IsCargoDrone);
            bool rendered = FlyingCarVisuals.Render(
                cameraInfo,
                vehicleID,
                ref data,
                position,
                rotation,
                cargoDrone
                || CityAirMobilityVehicleRules.ShouldShowLiftPods(data.Info),
                cargoDrone);
            if (rendered && cargoDrone && !_cargoRenderConfirmed)
            {
                _cargoRenderConfirmed = true;
                CityAirMobilityDiagnostics.Advanced("[CityAirMobility] Cargo-drone procedural white body"
                          + " and four animated cyan pod assemblies"
                          + " queued successfully for vehicle="
                          + vehicleID + ".");
            }
            else if (rendered && !cargoDrone && !_renderConfirmed)
            {
                _renderConfirmed = true;
                CityAirMobilityDiagnostics.Advanced("[CityAirMobility] Queued animated lift-pod hardware"
                          + " confirmed for vehicle="
                          + vehicleID + ".");
            }
        }
    }

    public sealed class CityAirMobilityThreading : ThreadingExtensionBase
    {
        private static readonly Queue<Action> MainThreadActions =
            new Queue<Action>();
        private bool _scheduleCargoNext;

        internal static void QueueMainThreadAction(Action action)
        {
            if (action == null)
                return;
            lock (MainThreadActions)
                MainThreadActions.Enqueue(action);
        }

        internal static void ClearMainThreadActions()
        {
            lock (MainThreadActions)
                MainThreadActions.Clear();
        }

        public override void OnUpdate(
            float realTimeDelta,
            float simulationTimeDelta)
        {
            while (true)
            {
                Action action;
                lock (MainThreadActions)
                {
                    if (MainThreadActions.Count == 0)
                        return;
                    action = MainThreadActions.Dequeue();
                }
                try
                {
                    action();
                }
                catch (Exception exception)
                {
                    Debug.LogError(
                        "[CityAirMobility] Main-thread action failed; later"
                        + " queued actions remain available. exception="
                        + exception);
                }
            }
        }

        public override void OnBeforeSimulationFrame()
        {
            EmergencyLandingProgressController.ObserveSimulationProgress();
            CityAirMobilityScanCoordinator.PumpSimulationThread();
            if (CityAirMobilityScanCoordinator.HasPendingRequest)
                return;

            FlyingCarFlightRegistry.PrioritizePendingLoadedFlights();
            if (FlyingCarFlightRegistry.PriorityPendingFlightCount != 0)
                return;

            // A complete orphan-recovery audit owns the fleet before any new
            // journey can be adopted. Existing registered flights continue
            // landing, but no passenger, service, ambulance or cargo take-off
            // can begin until a zero-orphan verification pass completes.
            if (!UniversalFlyingCarController.RecordlessOrphanGateComplete)
            {
                UniversalFlyingCarController
                    .ScheduleRecordlessOrphanRecovery();
                return;
            }

            if (AmbulanceFlightController.HasActiveFleetScan)
            {
                AmbulanceFlightController.ScheduleFromActiveFleet();
                return;
            }

            if (UniversalFlyingCarController.HasActiveFleetScan)
            {
                UniversalFlyingCarController.ScheduleFromActiveRoadFleet();
                return;
            }

            if (CargoDroneController.HasActiveFleetScan)
            {
                CargoDroneController.ScheduleFromActiveCargoFleet();
                return;
            }

            AmbulanceFlightController.ScheduleFromActiveFleet();
            if (CityAirMobilityScanCoordinator.HasPendingRequest)
                return;

            if (_scheduleCargoNext)
            {
                CargoDroneController.ScheduleFromActiveCargoFleet();
                if (CityAirMobilityScanCoordinator.HasPendingRequest)
                {
                    _scheduleCargoNext = false;
                    return;
                }

                UniversalFlyingCarController.ScheduleFromActiveRoadFleet();
                if (CityAirMobilityScanCoordinator.HasPendingRequest)
                    _scheduleCargoNext = true;
                return;
            }

            UniversalFlyingCarController.ScheduleFromActiveRoadFleet();
            if (CityAirMobilityScanCoordinator.HasPendingRequest)
            {
                _scheduleCargoNext = true;
                return;
            }

            CargoDroneController.ScheduleFromActiveCargoFleet();
            if (CityAirMobilityScanCoordinator.HasPendingRequest)
                _scheduleCargoNext = false;
        }
    }

    internal static class UniversalFlyingCarController
    {
        private const int VehicleCapacity =
            CityAirMobilityCapacity.UShortIdDomainExclusive;
        private const float EmergencyServiceMinimumFlightDistance = 250f;
        private const uint ScheduleIntervalMask = 127u;
        private const uint SummaryIntervalMask = 2047u;
        private const int MaximumServiceAdoptionsPerStep = 8;
        private const int MaximumPassengerAdoptionsPerStep = 1;
        private const float TransitionMaximumSpeed =
            FlyingCarFlightRegistry.AuthoritativeEndpointFrameSpeed;
        private const float TransitionAcceleration = CruiseAcceleration;
        private const float CruiseMaximumSpeed = 18.75f;
        private const float CruiseAcceleration = 2.5f;
        private const float KilometresPerHourPerVelocityUnit = 8f;
        private const float LandingOccupancyRadius = 8f;
        private const float FinalDescentSeparationRadius = 24f;
        private const float PassengerTrafficStepSearchRadius = 64f;
        private const float PassengerTrafficStepBodyClearance = 0.25f;
        private const float RecordlessOrphanMinimumTerrainClearance = 8f;
        private const float RecordlessOrphanRoadSearchRadius = 64f;
        private const float RecordlessOrphanRoadToleranceSqr = 36f;
        // The native network grid spans 17,280 metres. Its opposite corners
        // are less than 24,500 metres apart, so this covers every road in the
        // loaded city even when an unlimited-range flight ended far away.
        private const float RecordlessOrphanWholeCityRoadSearchRadius = 32768f;
        private const float LandingYawIncrementDegrees = 15f;
        private const int LandingYawCandidateCount = 24;
        private const uint AllLandingYawCandidatesBlocked =
            (1u << LandingYawCandidateCount) - 1u;
        private const float LandingColumnYawApplyTolerance = 0.25f;
        private const float LandingOccupancyHeight = 4f;
        private const int VehicleGridResolution = 54;
        private const float VehicleGridCellSize = 320f;
        private const float VehicleGridHalfExtent = 27f;
        private const Vehicle.Flags ServiceFlightBlockedFlags =
            Vehicle.Flags.Deleted
            | Vehicle.Flags.WaitingPath
            | Vehicle.Flags.Stopped
            | Vehicle.Flags.TakingOff
            | Vehicle.Flags.Flying
            | Vehicle.Flags.Landing
            | Vehicle.Flags.WaitingSpace
            | Vehicle.Flags.WaitingLoading
            | Vehicle.Flags.Parking
            | Vehicle.Flags.WaitingTarget
            | Vehicle.Flags.Arriving
            | Vehicle.Flags.Leaving;

        private static readonly uint[] AdoptedJourneyTokens = new uint[VehicleCapacity];
        private static readonly GetDriverInstanceDelegate DriverInstanceGetter =
            CreateDriverInstanceGetter();
        private static readonly PassengerStartPathFindDelegate
            PassengerStartPathFind = CreatePassengerStartPathFindDelegate();
        private static readonly HearseStartPathFindDelegate
            HearseStartPathFind = CreateHearseStartPathFindDelegate();
        private static readonly PoliceStartPathFindDelegate
            PoliceStartPathFind = CreatePoliceStartPathFindDelegate();

        private static FlyingCarFlightAdapter _adapter;
        private static GameObject _transitionProfileRoot;
        private static GameObject _cruiseProfileRoot;
        private static VehicleInfo _transitionProfile;
        private static VehicleInfo _cruiseProfile;
        private static VehicleInfo _cancellationProfile;
        private static GameObject _cancellationProfileRoot;
        private static int _scanCursor = 1;
        private static int _serviceScanCursor = 1;
        private static ActiveRoadFleetScan _activeFleetScan;
        private static string _activeFleetScanTicket;
        private static RecordlessOrphanRecoveryScan _orphanRecoveryScan;
        private static string _orphanRecoveryScanTicket;
        private static bool _recordlessOrphanGateComplete;
        private static bool _cruiseSpeedConfirmed;
        private static int _roadAdoptRejectConfiguration;
        private static int _roadAdoptRejectDestination;
        private static int _roadAdoptRejectDuplicateJourney;
        private static int _roadAdoptRejectWealth;
        private static int _roadAdoptRejectDistance;
        private static int _roadAdoptRejectLandingEndpoint;
        private static int _roadAdoptRejectColumn;
        private static int _roadAdoptRejectReservation;
        private static int _roadAdoptRejectNativeInitialization;

        public static bool HasActiveFleetScan
        {
            get { return _activeFleetScan != null; }
        }

        public static bool RecordlessOrphanGateComplete
        {
            get { return _recordlessOrphanGateComplete; }
        }

        public static bool NewFlightAdoptionAllowed
        {
            get
            {
                return FlyingCarFlightRegistry.LevelActive
                       && FlyingCarFlightRegistry
                              .PriorityPendingFlightCount == 0
                       && _recordlessOrphanGateComplete;
            }
        }

        public static void RequestPrimaryControlLandingAudit()
        {
            if (!FlyingCarFlightRegistry.LevelActive)
                return;
            EmergencyLandingProgressController.Begin();
            _recordlessOrphanGateComplete = false;
        }

        public static void Initialize(GameObject root)
        {
            VehicleWealthizerEligibilityBridge.Reset();
            ServiceFlightLifecycleDiagnostics.Reset();
            Array.Clear(AdoptedJourneyTokens, 0, AdoptedJourneyTokens.Length);
            _scanCursor = 1;
            _serviceScanCursor = 1;
            _activeFleetScan = null;
            _activeFleetScanTicket = null;
            _orphanRecoveryScan = null;
            _orphanRecoveryScanTicket = null;
            _recordlessOrphanGateComplete = false;
            _cruiseSpeedConfirmed = false;
            ResetRoadAdoptionDiagnostics();
            _adapter = root.GetComponent<FlyingCarFlightAdapter>();
            if (_adapter == null)
                _adapter = root.AddComponent<FlyingCarFlightAdapter>();
        }

        public static void Shutdown()
        {
            VehicleWealthizerEligibilityBridge.Reset();
            ServiceFlightLifecycleDiagnostics.Reset();
            _adapter = null;
            DestroyFlightProfiles();
            _scanCursor = 1;
            _serviceScanCursor = 1;
            _activeFleetScan = null;
            _activeFleetScanTicket = null;
            _orphanRecoveryScan = null;
            _orphanRecoveryScanTicket = null;
            _recordlessOrphanGateComplete = false;
            _cruiseSpeedConfirmed = false;
            ResetRoadAdoptionDiagnostics();
            Array.Clear(AdoptedJourneyTokens, 0, AdoptedJourneyTokens.Length);
        }

        public static void ScheduleRecordlessOrphanRecovery()
        {
            if (_recordlessOrphanGateComplete
                || !FlyingCarFlightRegistry.LevelActive)
            {
                return;
            }

            if (_orphanRecoveryScan != null)
            {
                if (_orphanRecoveryScanTicket == null)
                    QueueRecordlessOrphanRecoveryBatch(_orphanRecoveryScan);
                return;
            }

            VehicleManager manager = VehicleManager.instance;
            if (manager == null)
                return;
            int vehicleLimit = CityAirMobilityCapacity.GetUShortBufferLimit(
                manager.m_vehicles.m_size,
                manager.m_vehicles.m_buffer.Length);
            if (vehicleLimit <= 1)
            {
                _recordlessOrphanGateComplete = true;
                return;
            }

            _orphanRecoveryScan =
                new RecordlessOrphanRecoveryScan(manager, vehicleLimit);
            QueueRecordlessOrphanRecoveryBatch(_orphanRecoveryScan);
        }

        private static void QueueRecordlessOrphanRecoveryBatch(
            RecordlessOrphanRecoveryScan scan)
        {
            string ticket;
            if (CityAirMobilityScanCoordinator.TryQueue(
                    "recordless-airborne-orphan-recovery",
                    delegate { return scan.Step(); },
                    delegate { CompleteRecordlessOrphanRecovery(scan); },
                    delegate(Exception exception)
                    {
                        FailRecordlessOrphanRecovery(scan, exception);
                    },
                    out ticket))
            {
                _orphanRecoveryScanTicket = ticket;
                return;
            }

            RunRecordlessOrphanRecoveryLocally(scan, null);
        }

        private static void CompleteRecordlessOrphanRecovery(
            RecordlessOrphanRecoveryScan scan)
        {
            if (!ReferenceEquals(_orphanRecoveryScan, scan))
                return;
            _recordlessOrphanGateComplete = scan.VerifiedClear;
            _orphanRecoveryScan = null;
            _orphanRecoveryScanTicket = null;
        }

        private static void FailRecordlessOrphanRecovery(
            RecordlessOrphanRecoveryScan scan,
            Exception exception)
        {
            if (!ReferenceEquals(_orphanRecoveryScan, scan))
                return;
            RunRecordlessOrphanRecoveryLocally(scan, exception);
        }

        private static void RunRecordlessOrphanRecoveryLocally(
            RecordlessOrphanRecoveryScan scan,
            Exception managerException)
        {
            if (managerException != null)
            {
                Debug.LogWarning(
                    "[CityAirMobility] Orphan-recovery manager request"
                    + " failed; continuing the same gated audit locally."
                    + " exception=" + managerException);
            }
            if (!ReferenceEquals(_orphanRecoveryScan, scan))
                return;
            _orphanRecoveryScanTicket = null;
            bool completed = false;
            try
            {
                completed = scan.Step();
                if (completed)
                    _recordlessOrphanGateComplete = scan.VerifiedClear;
            }
            catch (Exception exception)
            {
                completed = true;
                _recordlessOrphanGateComplete = false;
                Debug.LogError(
                    "[CityAirMobility] Gated orphan recovery failed; new"
                    + " take-offs remain blocked: " + exception);
            }
            finally
            {
                if (completed && ReferenceEquals(_orphanRecoveryScan, scan))
                {
                    _orphanRecoveryScan = null;
                    _orphanRecoveryScanTicket = null;
                }
            }
        }

        private sealed class RecordlessOrphanRecoveryScan
        {
            private const int ObservationBatchSize = 8;
            private const int ReleaseBudgetPerStep = 2;

            private readonly VehicleManager _manager;
            private readonly int _vehicleLimit;
            private int _vehicleIndex = 1;
            private int _recoveredThisPass;
            private int _failedThisPass;
            private int _totalRecovered;
            private int _passes;

            public bool VerifiedClear { get; private set; }

            public RecordlessOrphanRecoveryScan(
                VehicleManager manager,
                int vehicleLimit)
            {
                _manager = manager;
                _vehicleLimit = vehicleLimit;
            }

            public bool Step()
            {
                if (!FlyingCarFlightRegistry.LevelActive)
                    return true;

                int remaining = ObservationBatchSize;
                int releaseBudget = ReleaseBudgetPerStep;
                while (_vehicleIndex < _vehicleLimit
                       && remaining-- > 0
                       && releaseBudget > 0)
                {
                    ushort vehicleId = (ushort)_vehicleIndex++;
                    ref Vehicle data =
                        ref _manager.m_vehicles.m_buffer[vehicleId];
                    bool qualified;
                    if (TryRecoverRecordlessAirborneOrphan(
                            vehicleId,
                            ref data,
                            out qualified))
                    {
                        _recoveredThisPass++;
                        _totalRecovered++;
                        releaseBudget--;
                    }
                    else if (qualified)
                    {
                        _failedThisPass++;
                        releaseBudget--;
                    }
                }

                if (_vehicleIndex < _vehicleLimit)
                    return false;

                _passes++;
                if (_recoveredThisPass == 0 && _failedThisPass == 0)
                {
                    VerifiedClear = true;
                    Debug.Log(
                        "[CityAirMobility] Gated airborne-orphan audit"
                        + " verified clear passes=" + _passes
                        + " recoveredAndLanded=" + _totalRecovered
                        + "; new take-offs may resume.");
                    return true;
                }

                Debug.LogWarning(
                    "[CityAirMobility] Gated airborne-orphan audit pass="
                    + _passes
                    + " recovered=" + _recoveredThisPass
                    + " unresolved=" + _failedThisPass
                    + "; all new take-offs remain blocked pending a clean"
                    + " verification pass.");
                _vehicleIndex = 1;
                _recoveredThisPass = 0;
                _failedThisPass = 0;
                return false;
            }
        }

        public static void ScheduleFromActiveRoadFleet()
        {
            SimulationManager simulation = SimulationManager.instance;
            if (!FlyingCarFlightRegistry.LevelActive
                || simulation == null)
            {
                return;
            }

            if (_activeFleetScan != null)
            {
                if (_activeFleetScanTicket == null)
                    QueueActiveRoadFleetBatch(_activeFleetScan);
                return;
            }

            if ((simulation.m_currentFrameIndex & ScheduleIntervalMask) != 0u)
                return;

            VehicleManager manager = VehicleManager.instance;
            if (manager == null || _adapter == null)
                return;
            int vehicleLimit = CityAirMobilityCapacity.GetUShortBufferLimit(
                manager.m_vehicles.m_size,
                manager.m_vehicles.m_buffer.Length);
            if (vehicleLimit <= 1)
                return;

            ActiveRoadFleetScan scan = new ActiveRoadFleetScan(
                manager,
                vehicleLimit,
                simulation.m_currentFrameIndex);
            _activeFleetScan = scan;
            QueueActiveRoadFleetBatch(scan);
        }

        private static void QueueActiveRoadFleetBatch(
            ActiveRoadFleetScan scan)
        {
            string ticket;
            if (CityAirMobilityScanCoordinator.TryQueue(
                    "active-road-fleet",
                    delegate
                    {
                        return scan.Step();
                    },
                    delegate
                    {
                        CompleteActiveRoadFleetBatch(scan);
                    },
                    delegate(Exception exception)
                    {
                        FailActiveRoadFleetScan(scan, exception);
                    },
                    out ticket))
            {
                _activeFleetScanTicket = ticket;
                return;
            }

            RunActiveRoadFleetScanLocally(scan, null);
        }

        public static void WritePersistentState(BinaryWriter writer)
        {
            int count = 0;
            for (int i = 1; i < AdoptedJourneyTokens.Length; i++)
            {
                if (AdoptedJourneyTokens[i] != 0u)
                    count++;
            }
            writer.Write(count);
            for (int i = 1; i < AdoptedJourneyTokens.Length; i++)
            {
                uint token = AdoptedJourneyTokens[i];
                if (token == 0u)
                    continue;
                writer.Write((ushort)i);
                writer.Write(token);
            }
        }

        public static int ReadPersistentState(
            BinaryReader reader,
            int version)
        {
            int count = reader.ReadInt32();
            if (count < 0 || count >= VehicleCapacity)
                throw new InvalidDataException(
                    "Invalid persisted road-journey token count.");
            int restored = 0;
            for (int i = 0; i < count; i++)
            {
                ushort vehicleId = reader.ReadUInt16();
                uint token = reader.ReadUInt32();
                if (vehicleId == 0 || token == 0u)
                    continue;
                vehicleId =
                    FlyingCarFlightRegistry.ResolveLoadedVehicleId(vehicleId);
                VehicleManager manager = VehicleManager.instance;
                if (version < 7
                    && manager != null
                    && vehicleId
                       < manager.m_vehicles.m_buffer.Length
                    && manager.m_vehicles.m_buffer[vehicleId].Info
                       != null
                    && manager.m_vehicles.m_buffer[vehicleId]
                           .Info.m_vehicleAI is AmbulanceAI)
                {
                    AmbulanceFlightController
                        .RestoreLegacyJourneyToken(
                            vehicleId,
                            token);
                    restored++;
                    continue;
                }
                AdoptedJourneyTokens[vehicleId] = token;
                restored++;
            }
            return restored;
        }

        public static void RemapLoadedVehicleState(
            ushort savedVehicleId,
            ushort loadedVehicleId)
        {
            if (savedVehicleId == 0
                || loadedVehicleId == 0
                || savedVehicleId == loadedVehicleId)
            {
                return;
            }
            if (AdoptedJourneyTokens[loadedVehicleId] == 0u)
            {
                AdoptedJourneyTokens[loadedVehicleId] =
                    AdoptedJourneyTokens[savedVehicleId];
            }
            AdoptedJourneyTokens[savedVehicleId] = 0u;
        }

        public static void DiscardLoadedVehicleState(ushort vehicleId)
        {
            if (vehicleId != 0)
                AdoptedJourneyTokens[vehicleId] = 0u;
        }

        public static void DiscardPersistentLoadState()
        {
            Array.Clear(
                AdoptedJourneyTokens,
                0,
                AdoptedJourneyTokens.Length);
        }

        internal static bool TryRecoverRecordlessAirborneOrphan(
            ushort vehicleId,
            ref Vehicle data,
            out bool qualified)
        {
            qualified = false;
            if (vehicleId == 0
                || data.Info == null
                || (data.m_flags
                    & (Vehicle.Flags.Created | Vehicle.Flags.Spawned))
                   != (Vehicle.Flags.Created | Vehicle.Flags.Spawned)
                || FlyingCarFlightRegistry.IsLoadBindingPending(vehicleId))
            {
                return false;
            }

            FlyingCarFlight existingFlight;
            if (FlyingCarFlightRegistry.TryGet(
                    vehicleId,
                    ref data,
                    out existingFlight))
            {
                return false;
            }

            VehicleAI ai = data.Info.m_vehicleAI;
            bool supportedRoadAi =
                ai is PassengerCarAI
                || ai is AmbulanceAI
                || ai is HearseAI
                || ai is PoliceCarAI;
            if (!supportedRoadAi)
                return false;

            Vector3 position = data.GetLastFramePosition();
            if (!IsFinitePosition(position))
                return false;
            TerrainManager terrain = TerrainManager.instance;
            if (terrain == null)
                return false;
            float terrainClearance =
                position.y - terrain.SampleDetailHeight(position);
            if (terrainClearance
                < RecordlessOrphanMinimumTerrainClearance)
            {
                return false;
            }

            PathUnit.Position pathA;
            PathUnit.Position pathB;
            float distanceA;
            float distanceB;
            bool roadFound = TryFindRecordlessOrphanRoad(
                position,
                ref data,
                RecordlessOrphanRoadSearchRadius,
                out pathA,
                out pathB,
                out distanceA,
                out distanceB);
            if (roadFound
                && IsWithinRecordlessOrphanRoadTolerance(
                    position,
                    pathA,
                    pathB,
                    distanceA,
                    distanceB))
            {
                return false;
            }

            qualified = true;
            string prefabName = data.Info.name ?? "<unnamed>";
            Vector3 destination;
            if (!TryResolveForcedRecoveryLanding(
                    vehicleId,
                    position,
                    ref data,
                    out destination)
                || !FlyingCarFlightRegistry.ForceGroundNativeVehicle(
                    vehicleId,
                    ref data,
                    destination))
            {
                Debug.LogWarning(
                    "[CityAirMobility] Could not force-ground qualified"
                    + " recordless airborne orphan vehicle=" + vehicleId
                    + " prefab=" + prefabName
                    + "; new take-offs remain blocked.");
                return false;
            }

            uint supersededPath = data.m_path;
            CommitFlightPathReplacement(ref data, ref supersededPath);
            ReleaseVehicle(vehicleId);
            bool continuationRequested = ai is AmbulanceAI
                ? AmbulanceFlightController
                    .RequestForcedRecoveryContinuation(
                        vehicleId,
                        ref data)
                : RequestNativeGroundContinuation(
                    ai,
                    vehicleId,
                    ref data);

            Debug.LogWarning(
                "[CityAirMobility] Force-grounded recordless airborne"
                + " orphan and returned it to vanilla vehicle=" + vehicleId
                + " prefab=" + prefabName
                + " terrainClearance="
                + terrainClearance.ToString("0.0")
                + " roadCorridorMatch=" + roadFound
                + " nativeContinuationRequested="
                + continuationRequested + ".");
            return true;
        }

        internal static bool TryResolveNearestCompatibleRoadLanding(
            ushort vehicleId,
            ref Vehicle data,
            out Vector3 destination)
        {
            return PrimaryControlRoadLandingResolver.TryResolve(
                vehicleId,
                ref data,
                out destination);
        }

        private static bool TryResolveForcedRecoveryLanding(
            ushort vehicleId,
            Vector3 airbornePosition,
            ref Vehicle data,
            out Vector3 destination)
        {
            return PrimaryControlRoadLandingResolver.TryResolve(
                vehicleId,
                ref data,
                out destination);
        }

        private static bool TryFindRecordlessOrphanRoad(
            Vector3 position,
            ref Vehicle data,
            float maxDistance,
            out PathUnit.Position pathA,
            out PathUnit.Position pathB,
            out float distanceA,
            out float distanceB)
        {
            // ItemClass.Service is a discrete enum, not a bit mask. Road
            // includes compatible ordinary and transit-vehicle road lanes;
            // PublicTransport denotes separate transit infrastructure and
            // must never be ORed into this argument.
            return PathManager.FindPathPosition(
                position,
                ItemClass.Service.Road,
                NetInfo.LaneType.Vehicle
                | NetInfo.LaneType.TransportVehicle,
                data.Info.m_vehicleType,
                data.Info.vehicleCategory,
                (data.m_flags
                    & (Vehicle.Flags.Importing
                       | Vehicle.Flags.Exporting)) != 0,
                false,
                maxDistance,
                false,
                false,
                (data.m_flags2 & Vehicle.Flags2.EventRoadPass) != 0,
                out pathA,
                out pathB,
                out distanceA,
                out distanceB);
        }

        private static bool TryReinitializeOrphanedFlight(
            ushort vehicleId,
            ref Vehicle data,
            Vector3 destination,
            bool forceDirectLanding)
        {
            if (_adapter == null || data.Info == null)
                return false;

            Vehicle.Flags originalFlags = data.m_flags;
            Vector4 originalTarget0 = data.m_targetPos0;
            Vector4 originalTarget1 = data.m_targetPos1;
            Vector4 originalTarget2 = data.m_targetPos2;
            Vector4 originalTarget3 = data.m_targetPos3;
            uint originalPath = data.m_path;
            Vehicle.Frame originalFrame0 = data.m_frame0;
            Vehicle.Frame originalFrame1 = data.m_frame1;
            Vehicle.Frame originalFrame2 = data.m_frame2;
            Vehicle.Frame originalFrame3 = data.m_frame3;
            Segment3 originalSegment = data.m_segment;
            Vector3 savedPosition = data.GetLastFramePosition();

            try
            {
                _adapter.m_info = GetFlightProfile(
                    data.Info,
                    Vehicle.Flags.Flying);
                if (!_adapter.BeginFlight(
                        vehicleId,
                        ref data,
                        savedPosition,
                        destination))
                {
                    throw new InvalidOperationException(
                        "Native HelicopterAI declined orphan landing"
                        + " reinitialization.");
                }

                data.m_path = 0u;
                data.m_flags &= ~(Vehicle.Flags.WaitingPath
                                  | Vehicle.Flags.WaitingSpace
                                  | Vehicle.Flags.Stopped
                                  | Vehicle.Flags.TakingOff
                                  | Vehicle.Flags.Landing
                                  | Vehicle.Flags.Leaving
                                  | Vehicle.Flags.Arriving
                                  | Vehicle.Flags.Parking);
                data.m_flags |= forceDirectLanding
                    ? Vehicle.Flags.Landing
                    : Vehicle.Flags.Flying;
                data.m_frame0 = originalFrame0;
                data.m_frame1 = originalFrame1;
                data.m_frame2 = originalFrame2;
                data.m_frame3 = originalFrame3;

                bool registered = forceDirectLanding
                    ? FlyingCarFlightRegistry
                        .TryForceRestoreRecoveryFlight(
                            vehicleId,
                            ref data,
                            destination)
                    : FlyingCarFlightRegistry.TryRestoreLoadedFlight(
                        vehicleId,
                        ref data,
                        destination);
                if (!registered)
                {
                    throw new InvalidOperationException(
                        "CAM could not reserve the orphan's validated"
                        + " landing destination.");
                }

                if (forceDirectLanding
                    && !FlyingCarFlightRegistry.ForceRecoveryTouchdown(
                        vehicleId,
                        ref data))
                {
                    throw new InvalidOperationException(
                        "CAM could not commit the forced recovery"
                        + " touchdown.");
                }

                if (originalPath != 0u && PathManager.instance != null)
                    PathManager.instance.ReleasePath(originalPath);
                return true;
            }
            catch (Exception exception)
            {
                FlyingCarFlightRegistry.Clear(vehicleId);
                data.m_flags = originalFlags;
                data.m_targetPos0 = originalTarget0;
                data.m_targetPos1 = originalTarget1;
                data.m_targetPos2 = originalTarget2;
                data.m_targetPos3 = originalTarget3;
                data.m_path = originalPath;
                data.m_frame0 = originalFrame0;
                data.m_frame1 = originalFrame1;
                data.m_frame2 = originalFrame2;
                data.m_frame3 = originalFrame3;
                data.m_segment = originalSegment;
                Debug.LogWarning(
                    "[CityAirMobility] Recordless orphan vehicle="
                    + vehicleId
                    + " retained its exact native state because controlled"
                    + " landing recovery failed: " + exception.Message);
                return false;
            }
        }

        private static bool IsWithinRecordlessOrphanRoadTolerance(
            Vector3 vehiclePosition,
            PathUnit.Position pathA,
            PathUnit.Position pathB,
            float distanceA,
            float distanceB)
        {
            bool resolved = false;
            Vector3 roadPosition;
            if (TryResolvePathPosition(pathA, out roadPosition))
            {
                resolved = true;
                if ((vehiclePosition - roadPosition).sqrMagnitude
                    <= RecordlessOrphanRoadToleranceSqr)
                {
                    return true;
                }
            }
            if (TryResolvePathPosition(pathB, out roadPosition))
            {
                resolved = true;
                if ((vehiclePosition - roadPosition).sqrMagnitude
                    <= RecordlessOrphanRoadToleranceSqr)
                {
                    return true;
                }
            }

            return !resolved
                   && Mathf.Min(distanceA, distanceB)
                      <= RecordlessOrphanRoadToleranceSqr;
        }

        private static bool TryResolvePathPosition(
            PathUnit.Position pathPosition,
            out Vector3 worldPosition)
        {
            worldPosition = Vector3.zero;
            if (pathPosition.m_segment == 0)
                return false;

            NetManager manager = NetManager.instance;
            if (manager == null)
                return false;
            try
            {
                uint laneId = PathManager.GetLaneID(pathPosition);
                if (laneId == 0u
                    || laneId >= (uint)manager.m_lanes.m_buffer.Length)
                {
                    return false;
                }
                worldPosition =
                    manager.m_lanes.m_buffer[laneId].CalculatePosition(
                        pathPosition.m_offset * 0.003921569f);
                return IsFinitePosition(worldPosition);
            }
            catch
            {
                return false;
            }
        }

        internal static bool IsFinitePositionForRecovery(Vector3 value)
        {
            return IsFinitePosition(value);
        }

        private static bool IsFinitePosition(Vector3 value)
        {
            return !float.IsNaN(value.x)
                   && !float.IsInfinity(value.x)
                   && !float.IsNaN(value.y)
                   && !float.IsInfinity(value.y)
                   && !float.IsNaN(value.z)
                   && !float.IsInfinity(value.z);
        }

        private static bool TryResolveLoadedFlightDestination(
            VehicleAI roadAi,
            ushort vehicleId,
            ref Vehicle data,
            bool hasPreferredDestination,
            Vector3 preferredDestination,
            out Vector3 destination,
            out uint journeyToken)
        {
            destination = Vector3.zero;
            journeyToken = 0u;

            PassengerCarAI passengerCarAi = roadAi as PassengerCarAI;
            if (passengerCarAi != null)
            {
                ushort driverId;
                uint citizenId;
                ushort targetBuilding;
                if (!TryResolveDestination(
                        passengerCarAi,
                        vehicleId,
                        ref data,
                        out driverId,
                        out citizenId,
                        out targetBuilding,
                        out journeyToken,
                        out destination))
                {
                    return false;
                }
                Vector3 clearDestination;
                bool resolved = hasPreferredDestination
                    ? CargoDroneDispatchContext
                        .TryRetainOrResolveRoadMarginTargetPosition(
                            destination,
                            targetBuilding,
                            vehicleId,
                            ref data,
                            preferredDestination,
                            out clearDestination)
                    : CargoDroneDispatchContext
                        .TryResolveClearRoadMarginTargetPosition(
                            destination,
                            targetBuilding,
                            vehicleId,
                            ref data,
                            false,
                            out clearDestination);
                if (!resolved)
                {
                    return false;
                }
                destination = clearDestination;
                return true;
            }

            if (!(roadAi is HearseAI)
                && !(roadAi is PoliceCarAI))
            {
                return false;
            }

            ushort serviceTarget;
            return TryResolveServiceDestination(
                vehicleId,
                ref data,
                out serviceTarget,
                out journeyToken,
                out destination,
                false,
                hasPreferredDestination,
                preferredDestination);
        }

        internal static bool TryResolveCurrentRoadsideDestination(
            ushort vehicleId,
            ref Vehicle data,
            out Vector3 destination)
        {
            return TryResolveCurrentRoadsideDestination(
                vehicleId,
                ref data,
                false,
                Vector3.zero,
                out destination);
        }

        internal static bool TryResolveCurrentRoadsideDestination(
            ushort vehicleId,
            ref Vehicle data,
            bool hasPreferredDestination,
            Vector3 preferredDestination,
            out Vector3 destination)
        {
            uint ignoredJourneyToken;
            VehicleAI roadAi = data.Info == null
                ? null
                : data.Info.m_vehicleAI;
            return TryResolveLoadedFlightDestination(
                roadAi,
                vehicleId,
                ref data,
                hasPreferredDestination,
                preferredDestination,
                out destination,
                out ignoredJourneyToken);
        }

        private static bool HasEnabledRoadCategory()
        {
            return CityAirMobilitySettings.Enabled
                   || CityAirMobilitySettings.AllowPoliceCars
                   || CityAirMobilitySettings.AllowHearses
                   || CityAirMobilitySettings.AllowPrisonerTransport;
        }

        private static void CompleteActiveRoadFleetBatch(
            ActiveRoadFleetScan scan)
        {
            if (!ReferenceEquals(_activeFleetScan, scan))
                return;

            _activeFleetScanTicket = null;
            _activeFleetScan = null;
        }

        private static void FailActiveRoadFleetScan(
            ActiveRoadFleetScan scan,
            Exception exception)
        {
            if (!ReferenceEquals(_activeFleetScan, scan))
                return;

            RunActiveRoadFleetScanLocally(scan, exception);
        }

        private static void RunActiveRoadFleetScanLocally(
            ActiveRoadFleetScan scan,
            Exception managerException)
        {
            if (managerException != null)
            {
                Debug.LogWarning(
                    "[CityAirMobility] Active-road manager request failed;"
                    + " resuming the same scan through the local scheduler."
                    + " exception="
                    + managerException);
            }

            if (!ReferenceEquals(_activeFleetScan, scan))
                return;
            _activeFleetScanTicket = null;
            bool completed = false;
            try
            {
                completed = scan.Step();
            }
            catch (Exception exception)
            {
                completed = true;
                Debug.LogError(
                    "[CityAirMobility] Active-road local fallback failed: "
                    + exception);
            }
            finally
            {
                if (completed && ReferenceEquals(_activeFleetScan, scan))
                {
                    _activeFleetScan = null;
                    _activeFleetScanTicket = null;
                }
            }
        }

        private sealed class ActiveRoadFleetScan
        {
            private const int ObservationBatchSize = 256;
            private const int CandidateRevalidationBatchSize = 16;
            private const int CountPhase = 0;
            private const int ServicePhase = 1;
            private const int CarPhase = 2;
            private const int CompletePhase = 3;

            private readonly VehicleManager _manager;
            private readonly int _vehicleLimit;
            private readonly uint _scheduledFrame;

            private int _phase;
            private int _vehicleIndex = 1;
            private int _phaseStart;
            private int _passengerCars;
            private int _policeCars;
            private int _hearses;
            private int _prisonerTransports;
            private int _activeCarFlights;
            private int _activePoliceCarFlights;
            private int _activeHearseFlights;
            private int _activePrisonerTransportFlights;
            private int _eligibleCars;
            private int _eligiblePoliceCars;
            private int _eligibleHearses;
            private int _eligiblePrisonerTransport;
            private int _maximumFlights;
            private int _availableCarSlots;
            private int _adopted;
            private int _adoptedPoliceCars;
            private int _adoptedHearses;
            private int _adoptedPrisonerTransport;
            private int _adoptedPassengerCars;
            private bool _summaryEmitted;

            public ActiveRoadFleetScan(
                VehicleManager manager,
                int vehicleLimit,
                uint scheduledFrame)
            {
                _manager = manager;
                _vehicleLimit = vehicleLimit;
                _scheduledFrame = scheduledFrame;
            }

            public bool Step()
            {
                if (!FlyingCarFlightRegistry.LevelActive)
                    return true;

                if (_phase == CountPhase)
                    return StepCount();
                if (_phase == ServicePhase)
                    return StepServiceAdoption();
                if (_phase == CarPhase)
                    return StepCarAdoption();

                EmitSummary();
                return true;
            }

            private bool StepCount()
            {
                int remaining = ObservationBatchSize;
                while (_vehicleIndex < _vehicleLimit && remaining-- > 0)
                {
                    ushort vehicleId = (ushort)_vehicleIndex;
                    ref Vehicle data =
                        ref _manager.m_vehicles.m_buffer[vehicleId];
                    bool passengerCar = IsSpawnedPassengerCar(ref data);
                    bool policeCar = IsSpawnedPoliceCar(ref data);
                    bool hearse = IsSpawnedHearse(ref data);
                    bool prisonerTransport =
                        IsSpawnedPrisonerTransport(ref data);
                    if (passengerCar)
                        _passengerCars++;
                    if (policeCar)
                        _policeCars++;
                    if (hearse)
                        _hearses++;
                    if (prisonerTransport)
                        _prisonerTransports++;

                    if (passengerCar
                        || policeCar
                        || hearse
                        || prisonerTransport)
                    {
                        bool highlighted =
                            FlyingCarFlightRegistry.IsHighlighted(
                                vehicleId,
                                ref data);
                        if (highlighted)
                        {
                            if (hearse)
                                _activeHearseFlights++;
                            else if (prisonerTransport)
                                _activePrisonerTransportFlights++;
                            else if (policeCar)
                                _activePoliceCarFlights++;
                            else if (passengerCar)
                                _activeCarFlights++;
                        }
                        else if (CityAirMobilitySettings.Enabled
                                 && passengerCar
                                 && IsRoadCandidate(ref data))
                        {
                            _eligibleCars++;
                        }
                        else if (CityAirMobilitySettings.AllowPoliceCars
                                 && policeCar
                                 && IsPoliceCarCandidate(ref data))
                        {
                            _eligiblePoliceCars++;
                        }
                        else if (CityAirMobilitySettings.AllowHearses
                                 && hearse
                                 && IsHearseCandidate(ref data))
                        {
                            _eligibleHearses++;
                        }
                        else if (CityAirMobilitySettings.AllowPrisonerTransport
                                 && prisonerTransport
                                 && IsPrisonerTransportCandidate(ref data))
                        {
                            _eligiblePrisonerTransport++;
                        }
                    }

                    _vehicleIndex++;
                }

                if (_vehicleIndex < _vehicleLimit)
                    return false;

                _maximumFlights = CityAirMobilitySettings.Enabled
                    ? _passengerCars
                      * CityAirMobilitySettings.MaximumFlyingSharePercent
                      / 100
                    : 0;
                _availableCarSlots =
                    _maximumFlights - _activeCarFlights;
                if (!HasEnabledRoadCategory())
                {
                    _phase = CompletePhase;
                    EmitSummary();
                    return true;
                }
                _phase = ServicePhase;
                _phaseStart = Mathf.Clamp(
                    _serviceScanCursor,
                    1,
                    _vehicleLimit - 1);
                _vehicleIndex = _phaseStart;
                return false;
            }

            private bool StepServiceAdoption()
            {
                if ((_eligiblePoliceCars <= 0
                     && _eligibleHearses <= 0
                     && _eligiblePrisonerTransport <= 0))
                {
                    _serviceScanCursor = _vehicleIndex;
                    BeginCarPhase();
                    return false;
                }

                int observationsRemaining = ObservationBatchSize;
                int candidatesRemaining = CandidateRevalidationBatchSize;
                int adoptionsRemaining = MaximumServiceAdoptionsPerStep;
                while (observationsRemaining-- > 0
                       && candidatesRemaining > 0
                       && adoptionsRemaining > 0)
                {
                    ushort vehicleId = (ushort)_vehicleIndex;
                    ref Vehicle data =
                        ref _manager.m_vehicles.m_buffer[vehicleId];
                    if (_eligiblePoliceCars > 0
                             && CityAirMobilitySettings.AllowPoliceCars
                             && IsPoliceCarCandidate(ref data))
                    {
                        candidatesRemaining--;
                        if (TryAdoptActivePoliceCar(vehicleId, ref data))
                        {
                            _adopted++;
                            _adoptedPoliceCars++;
                            adoptionsRemaining--;
                        }
                    }
                    else if (_eligibleHearses > 0
                             && CityAirMobilitySettings.AllowHearses
                             && IsHearseCandidate(ref data))
                    {
                        candidatesRemaining--;
                        if (TryAdoptActiveHearse(vehicleId, ref data))
                        {
                            _adopted++;
                            _adoptedHearses++;
                            adoptionsRemaining--;
                        }
                    }
                    else if (_eligiblePrisonerTransport > 0
                             && CityAirMobilitySettings.AllowPrisonerTransport
                             && IsPrisonerTransportCandidate(ref data))
                    {
                        candidatesRemaining--;
                        if (TryAdoptActivePoliceCar(vehicleId, ref data))
                        {
                            _adopted++;
                            _adoptedPrisonerTransport++;
                            adoptionsRemaining--;
                        }
                    }

                    AdvanceVehicleIndex();
                    if (_vehicleIndex == _phaseStart)
                    {
                        _serviceScanCursor = _vehicleIndex;
                        BeginCarPhase();
                        break;
                    }
                }
                return false;
            }

            private void BeginCarPhase()
            {
                _phase = CarPhase;
                _phaseStart = Mathf.Clamp(
                    _scanCursor,
                    1,
                    _vehicleLimit - 1);
                _vehicleIndex = _phaseStart;
            }

            private bool StepCarAdoption()
            {
                if (!CityAirMobilitySettings.Enabled
                    || _availableCarSlots <= 0
                    || _eligibleCars <= 0)
                {
                    _scanCursor = _vehicleIndex;
                    _phase = CompletePhase;
                    EmitSummary();
                    return true;
                }

                int observationsRemaining = ObservationBatchSize;
                int candidatesRemaining = CandidateRevalidationBatchSize;
                int adoptionsRemaining = MaximumPassengerAdoptionsPerStep;
                while (observationsRemaining-- > 0
                       && candidatesRemaining > 0
                       && adoptionsRemaining > 0)
                {
                    ushort vehicleId = (ushort)_vehicleIndex;
                    ref Vehicle data =
                        ref _manager.m_vehicles.m_buffer[vehicleId];
                    if (IsRoadCandidate(ref data))
                    {
                        candidatesRemaining--;
                        if (TryAdoptActiveRoadCar(vehicleId, ref data))
                        {
                            _adopted++;
                            _adoptedPassengerCars++;
                            _availableCarSlots--;
                            adoptionsRemaining--;
                        }
                    }

                    AdvanceVehicleIndex();
                    if (_vehicleIndex == _phaseStart
                        || _availableCarSlots <= 0)
                    {
                        _scanCursor = _vehicleIndex;
                        _phase = CompletePhase;
                        EmitSummary();
                        return true;
                    }
                }

                return false;
            }

            private void AdvanceVehicleIndex()
            {
                _vehicleIndex++;
                if (_vehicleIndex >= _vehicleLimit)
                    _vehicleIndex = 1;
            }

            private void EmitSummary()
            {
                if (_summaryEmitted)
                    return;

                _summaryEmitted = true;
                if (_adopted <= 0
                    && (_scheduledFrame & SummaryIntervalMask) != 0u)
                {
                    return;
                }

                CityAirMobilityDiagnostics.Advanced(
                    "[CityAirMobility] Active-road scheduler:"
                    + " passengerCars=" + _passengerCars
                    + " policeCars=" + _policeCars
                    + " hearses=" + _hearses
                    + " prisonerTransports=" + _prisonerTransports
                    + " eligible=" + _eligibleCars
                    + " eligiblePoliceCars=" + _eligiblePoliceCars
                    + " eligibleHearses=" + _eligibleHearses
                    + " eligiblePrisonerTransport="
                    + _eligiblePrisonerTransport
                    + " activeCarFlights=" + _activeCarFlights
                    + " activePoliceCarFlights="
                    + _activePoliceCarFlights
                    + " activeHearseFlights="
                    + _activeHearseFlights
                    + " activePrisonerTransportFlights="
                    + _activePrisonerTransportFlights
                    + " carCap=" + _maximumFlights
                    + " adopted=" + _adopted
                    + " adoptedPoliceCars=" + _adoptedPoliceCars
                    + " adoptedHearses=" + _adoptedHearses
                    + " adoptedPrisonerTransport="
                    + _adoptedPrisonerTransport
                    + " adoptedPassengerCars="
                    + _adoptedPassengerCars
                    + " roadAdoptRejectConfiguration="
                    + _roadAdoptRejectConfiguration
                    + " roadAdoptRejectDestination="
                    + _roadAdoptRejectDestination
                    + " roadAdoptRejectDuplicateJourney="
                    + _roadAdoptRejectDuplicateJourney
                    + " roadAdoptRejectWealth="
                    + _roadAdoptRejectWealth
                    + " roadAdoptRejectDistance="
                    + _roadAdoptRejectDistance
                    + " roadAdoptRejectLandingEndpoint="
                    + _roadAdoptRejectLandingEndpoint
                    + " roadAdoptRejectColumn="
                    + _roadAdoptRejectColumn
                    + " roadAdoptRejectReservation="
                    + _roadAdoptRejectReservation
                    + " roadAdoptRejectNativeInitialization="
                    + _roadAdoptRejectNativeInitialization
                    + " maximumServiceAdoptionsPerStep="
                    + MaximumServiceAdoptionsPerStep
                    + " maximumPassengerAdoptionsPerStep="
                    + MaximumPassengerAdoptionsPerStep
                    + " observationsPerStep="
                    + ObservationBatchSize
                    + " candidateRevalidationsPerStep="
                    + CandidateRevalidationBatchSize
                    + " lifecycleContainment=per-vehicle"
                    + " scanOwner=Scratchy's Scan Manager.");
                ResetRoadAdoptionDiagnostics();
            }
        }

        public static bool RunManagedSimulation(
            VehicleAI roadAi,
            ushort vehicleId,
            ref Vehicle data,
            Vector3 physicsLodRefPos)
        {
            if (roadAi is AmbulanceAI || roadAi is CargoDroneAI)
                return false;

            FlyingCarFlight flight;
            if (!FlyingCarFlightRegistry.TryGet(vehicleId, ref data, out flight))
                return false;

            if (!CityAirMobilitySettings
                    .IsPrimaryFlightControlEnabled(data.Info)
                && flight.Phase == FlyingCarPhase.Flying
                && !flight.PrimaryControlLanding)
            {
                Vector3 nearestRoad;
                if (!TryResolveNearestCompatibleRoadLanding(
                        vehicleId,
                        ref data,
                        out nearestRoad)
                    || !FlyingCarFlightRegistry
                        .ForcePrimaryControlLanding(
                            vehicleId,
                            ref data,
                            nearestRoad))
                {
                    AirborneFlightPrimitives.HoldForLandingClearance(
                        vehicleId,
                        ref data);
                    return true;
                }

                Debug.LogWarning(
                    "[CityAirMobility] Primary flight control disabled;"
                    + " diverting active road vehicle=" + vehicleId
                    + " prefab="
                    + (data.Info == null ? "<missing>" : data.Info.name)
                    + " to nearest compatible road point=" + nearestRoad
                    + ".");
                FlyingCarFlightRegistry.TryGet(
                    vehicleId,
                    ref data,
                    out flight);
            }

            PassengerCarAI passengerAi = roadAi as PassengerCarAI;
            string confusedReason;
            if (passengerAi != null
                && flight.Phase == FlyingCarPhase.Flying
                && IsManagedPassengerConfused(
                    passengerAi,
                    vehicleId,
                    ref data,
                    out confusedReason)
                && FlyingCarFlightRegistry.ForceConfusedPassengerLanding(
                    vehicleId,
                    ref data))
            {
                Debug.LogWarning(
                    "[CityAirMobility] Forced confused managed passenger"
                    + " car to land vehicle=" + vehicleId
                    + " prefab="
                    + (data.Info == null ? "<missing>" : data.Info.name)
                    + " reason=" + confusedReason
                    + "; the existing reserved terminal and exact vehicle"
                    + " journey remain intact.");
                FlyingCarFlightRegistry.TryGet(
                    vehicleId,
                    ref data,
                    out flight);
            }

            if (flight.Phase == FlyingCarPhase.Flying)
            {
                if (_adapter == null)
                {
                    StabilizeLandingHandoff(ref data);
                    Vector4 heldPosition = data.GetLastFramePosition();
                    data.m_targetPos0 = heldPosition;
                    data.m_targetPos1 = heldPosition;
                    data.m_targetPos2 = heldPosition;
                    data.m_targetPos3 = heldPosition;
                    return true;
                }

                if ((data.m_flags & Vehicle.Flags.Landing) != 0)
                {
                    if (!LandingTrafficController.MayAdvance(
                            vehicleId,
                            ref data,
                            flight.Destination))
                        return true;

                    if (FlyingCarFlightRegistry.RunAuthoritativeLandingStep(
                            vehicleId,
                            ref data))
                    {
                        CityAirMobilityDiagnostics.Advanced("[CityAirMobility] Vehicle " + vehicleId
                                  + " completed its authoritative vertical landing.");
                        StabilizeLandingHandoff(ref data);
                        bool nativeContinuationAccepted =
                            CompleteRoadLandingAndReturnToVanilla(
                            roadAi,
                            vehicleId,
                            ref data,
                            "authoritative touchdown");
                        return !nativeContinuationAccepted;
                    }
                    return true;
                }

                _adapter.m_info = GetFlightProfile(data.Info, data.m_flags);
                PrepareLiveRotationForSimulation(ref data);
                _adapter.RunFlightStep(vehicleId, ref data, physicsLodRefPos);
                FlyingCarFlightRegistry.EnforceTakeoffColumnAfterSimulation(
                    vehicleId,
                    ref data);
                ConfirmCruiseSpeed(vehicleId, ref data);

                FlyingCarFlight updatedFlight;
                if (FlyingCarFlightRegistry.TryGet(
                        vehicleId,
                        ref data,
                        out updatedFlight)
                    && updatedFlight.Phase == FlyingCarPhase.AwaitingGroundPath)
                {
                    FlyingCarFlightRegistry
                        .BeginAuthoritativeRoadLandingAfterNativeArrival(
                            vehicleId,
                            ref data);
                }
                return true;
            }

            if (flight.Phase == FlyingCarPhase.AwaitingGroundPath)
            {
                FlyingCarFlightRegistry
                    .BeginAuthoritativeRoadLandingAfterNativeArrival(
                        vehicleId,
                        ref data);
                return true;
            }

            if (flight.Phase == FlyingCarPhase.NativeGroundPathPending)
            {
                FlyingCarFlightRegistry.Clear(vehicleId);
                return false;
            }

            if (flight.Phase == FlyingCarPhase.SurfaceRoadHandoff)
            {
                return !CompleteRoadLandingAndReturnToVanilla(
                    roadAi,
                    vehicleId,
                    ref data,
                    "legacy surface-handoff migration");
            }

            return false;
        }

        private static bool IsManagedPassengerConfused(
            PassengerCarAI ai,
            ushort vehicleId,
            ref Vehicle data,
            out string reason)
        {
            reason = string.Empty;
            CitizenManager manager = CitizenManager.instance;
            if (DriverInstanceGetter == null || manager == null)
                return false;

            ushort driverId = DriverInstanceGetter(
                ai,
                vehicleId,
                ref data);
            int limit = CityAirMobilityCapacity.GetUShortBufferLimit(
                manager.m_instances.m_size,
                manager.m_instances.m_buffer.Length);
            if (driverId == 0 || driverId >= limit)
            {
                reason = "missing-driver";
                return true;
            }

            ref CitizenInstance driver =
                ref manager.m_instances.m_buffer[driverId];
            if (driver.m_targetBuilding != 0)
                return false;

            reason = "empty-native-destination";
            return true;
        }

        private static bool CompleteRoadLandingAndReturnToVanilla(
            VehicleAI roadAi,
            ushort vehicleId,
            ref Vehicle data,
            string completion)
        {
            Vector3 touchdown = data.GetLastFramePosition();
            if (!CargoDroneDispatchContext
                    .IsTerrainSupportedRoadMargin(touchdown))
            {
                Vector3 supportedDestination;
                FlyingCarFlight landingFlight;
                bool forcedPrimaryLanding =
                    FlyingCarFlightRegistry.TryGet(
                        vehicleId,
                        ref data,
                        out landingFlight)
                    && landingFlight.PrimaryControlLanding;
                bool resolved = forcedPrimaryLanding
                    ? TryResolveNearestCompatibleRoadLanding(
                        vehicleId,
                        ref data,
                        out supportedDestination)
                    : TryResolveCurrentRoadsideDestination(
                        vehicleId,
                        ref data,
                        out supportedDestination);
                if (resolved
                    && (supportedDestination - touchdown).sqrMagnitude > 1f
                    && FlyingCarFlightRegistry
                        .TryRedirectUnsupportedRoadLanding(
                            vehicleId,
                            ref data,
                            supportedDestination))
                {
                    Debug.LogWarning(
                        "[CityAirMobility] Redirected unsupported touchdown"
                        + " before vanilla handback vehicle=" + vehicleId + ".");
                    return false;
                }

                HoldAtLanding(ref data);
                Debug.LogWarning(
                    "[CityAirMobility] Retained airborne ownership because"
                    + " no terrain-supported vanilla handback exists for"
                    + " vehicle=" + vehicleId + ".");
                return false;
            }

            RestoreFlightFlags(ref data);
            StabilizeLandingHandoff(ref data);
            Vector4 groundedPosition = data.GetLastFramePosition();
            data.m_targetPos0 = groundedPosition;
            data.m_targetPos1 = groundedPosition;
            data.m_targetPos2 = groundedPosition;
            data.m_targetPos3 = groundedPosition;
            if (roadAi is HearseAI)
            {
                ServiceFlightLifecycleDiagnostics.RecordTouchdown(
                    vehicleId,
                    ref data,
                    ServiceFlightCategory.Hearse);
            }

            FlyingCarFlightRegistry.Clear(vehicleId);
            data.m_flags &= ~Vehicle.Flags.Stopped;
            bool continuationRequested = RequestNativeGroundContinuation(
                roadAi,
                vehicleId,
                ref data);
            if (!continuationRequested)
            {
                if (roadAi is PassengerCarAI)
                {
                    ReleaseIrrecoverablePassengerVehicle(
                        vehicleId,
                        ref data,
                        completion);
                }
                else
                {
                    Debug.LogWarning(
                        "[CityAirMobility] Grounded road vehicle=" + vehicleId
                        + " declined its one native continuation request after "
                        + completion
                        + "; CAM has ended ownership and will not retry,"
                        + " reland or suppress release.");
                }
            }
            CityAirMobilityDiagnostics.Advanced(
                "[CityAirMobility] Grounded road vehicle=" + vehicleId
                + " returned to " + roadAi.GetType().Name
                + " after " + completion
                + " continuationRequested=" + continuationRequested + ".");
            return continuationRequested;
        }

        private static void ReleaseIrrecoverablePassengerVehicle(
            ushort vehicleId,
            ref Vehicle data,
            string completion)
        {
            VehicleManager manager = VehicleManager.instance;
            if (manager == null)
            {
                Debug.LogWarning(
                    "[CityAirMobility] Grounded passenger vehicle=" + vehicleId
                    + " declined its one native continuation request after "
                    + completion
                    + ", but the native vehicle manager was unavailable;"
                    + " CAM has ended ownership.");
                return;
            }

            int vehicleLimit = CityAirMobilityCapacity.GetUShortBufferLimit(
                manager.m_vehicles.m_size,
                manager.m_vehicles.m_buffer.Length);
            if (vehicleId == 0 || vehicleId >= vehicleLimit)
            {
                Debug.LogWarning(
                    "[CityAirMobility] Could not release an irrecoverable"
                    + " grounded passenger vehicle after " + completion
                    + " because its native identity was out of range: vehicle="
                    + vehicleId + ".");
                return;
            }

            VehicleInfo expectedInfo = data.Info;
            uint expectedCitizenUnits = data.m_citizenUnits;
            try
            {
                manager.ReleaseVehicle(vehicleId);
            }
            catch (Exception exception)
            {
                Debug.LogError(
                    "[CityAirMobility] Native release failed for irrecoverable"
                    + " grounded passenger vehicle=" + vehicleId
                    + " after " + completion + ": " + exception.Message);
                return;
            }

            ref Vehicle current = ref manager.m_vehicles.m_buffer[vehicleId];
            bool released = (current.m_flags & Vehicle.Flags.Created) == 0
                            || current.Info != expectedInfo
                            || current.m_citizenUnits != expectedCitizenUnits;
            if (released)
            {
                Debug.LogWarning(
                    "[CityAirMobility] Released irrecoverable grounded"
                    + " passenger vehicle=" + vehicleId
                    + " through the native vehicle manager after its one"
                    + " continuation request was declined following "
                    + completion + ".");
                return;
            }

            Debug.LogWarning(
                "[CityAirMobility] Native release of irrecoverable grounded"
                + " passenger vehicle=" + vehicleId
                + " was deferred by another lifecycle owner after "
                + completion
                + "; CAM has ended ownership and will not bypass that"
                + " owner's safety boundary.");
        }

        internal static void RestoreGroundedSpawnAfterRejectedContinuation(
            ushort vehicleId,
            ref Vehicle data,
            Vector3 groundedPosition,
            bool wasSpawned)
        {
            if (!wasSpawned
                || (data.m_flags & Vehicle.Flags.Spawned) != 0)
            {
                return;
            }

            try
            {
                Vehicle.Frame frame = data.GetLastFrameData();
                frame.m_position = groundedPosition;
                frame.m_velocity = Vector3.zero;
                frame.m_swayPosition = Vector3.zero;
                frame.m_swayVelocity = Vector3.zero;
                data.SetFrameData(
                    SimulationManager.instance.m_currentFrameIndex,
                    frame);
                data.Spawn(vehicleId);
            }
            catch (Exception exception)
            {
                Debug.LogError(
                    "[CityAirMobility] Could not restore grounded vehicle="
                    + vehicleId
                    + " after its concrete native AI rejected continuation: "
                    + exception.Message);
            }
        }

        public static bool UpdateManagedFrame(
            ushort vehicleId,
            ref Vehicle data,
            ref Vehicle.Frame frameData)
        {
            if (data.Info != null
                && (data.Info.m_vehicleAI is AmbulanceAI
                    || CargoDronePrefab.IsDedicated(data.Info)))
            {
                return false;
            }
            if (!FlyingCarFlightRegistry.IsFlying(vehicleId, ref data) || _adapter == null)
                return false;

            if ((data.m_flags & Vehicle.Flags.Landing) != 0)
            {
                ApplyVisualBank(ref frameData);
                frameData.m_swayPosition = Vector3.zero;
                frameData.m_swayVelocity = Vector3.zero;
                ApplyEmergencyServicePresentation(ref data, ref frameData);
                return true;
            }

            _adapter.m_info = GetFlightProfile(data.Info, data.m_flags);
            _adapter.UpdateFlightFrame(vehicleId, ref data, ref frameData);
            FlyingCarFlight flight;
            if (FlyingCarFlightRegistry.TryGet(vehicleId, ref data, out flight))
            {
                Vector3 lastSafePosition;
                FlyingCarFlightRegistry.TryGetLastSafePosition(
                    vehicleId,
                    ref data,
                    out lastSafePosition);
                FlyingCarCollisionAvoidance.ApplyManagedFlightRules(
                    vehicleId,
                    ref data,
                    flight.Destination,
                    lastSafePosition,
                    ref frameData);
            }
            FlyingCarFlightRegistry.ApplyVanillaTransitionGeometry(
                vehicleId,
                ref data,
                ref frameData);
            ApplyVisualBank(ref frameData);
            frameData.m_swayPosition.x = 0f;
            frameData.m_swayPosition.z = 0f;
            FlyingCarFlightRegistry.RecordSafePosition(
                vehicleId,
                ref data,
                frameData.m_position);
            ApplyEmergencyServicePresentation(ref data, ref frameData);
            return true;
        }

        public static void ReleaseVehicle(ushort vehicleId)
        {
            FlyingCarFlightRegistry.Clear(vehicleId);
            if (vehicleId != 0)
                AdoptedJourneyTokens[vehicleId] = 0u;
        }


        public static Matrix4x4 CalculateAirBodyMatrix(
            Vehicle.Flags flags,
            ref Vector3 position,
            ref Quaternion rotation,
            ref Vector3 scale,
            ref Vector3 swayPosition)
        {
            if (_adapter == null)
                return Matrix4x4.TRS(position, rotation, scale);

            Quaternion levelRotation = VisualBankRotation(rotation);
            Vector3 levelSway = swayPosition;
            levelSway.x = 0f;
            levelSway.z = 0f;
            return _adapter.CalculateFlightBodyMatrix(
                flags,
                ref position,
                ref levelRotation,
                ref scale,
                ref levelSway);
        }

        public static Quaternion LevelFlightRotation(Quaternion rotation)
        {
            Vector3 forward = rotation * Vector3.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.0001f)
            {
                Vector3 right = rotation * Vector3.right;
                right.y = 0f;
                forward = right.sqrMagnitude < 0.0001f
                    ? Vector3.forward
                    : Vector3.Cross(right.normalized, Vector3.up);
            }

            return Quaternion.LookRotation(forward.normalized, Vector3.up);
        }

        private const float MaximumVisualBankDegrees = 8f;
        private const float VisualBankDegreesPerRadian =
            Mathf.Rad2Deg * 1.2f;
        private const float MaximumFlightAngularVelocity = 0.2f;
        private const float LandingAngularVelocityResponsePerFrame = 0.04f;

        internal static void PrepareLiveRotationForSimulation(
            ref Vehicle data)
        {
            SimulationManager simulation = SimulationManager.instance;
            if (simulation == null)
                return;

            Vehicle.Frame frame = data.GetLastFrameData();
            frame.m_rotation = LevelFlightRotation(frame.m_rotation);
            data.SetFrameData(simulation.m_currentFrameIndex, frame);
        }

        internal static void ApplyVisualBank(ref Vehicle.Frame frame)
        {
            Quaternion levelRotation =
                LevelFlightRotation(frame.m_rotation);
            float bankDegrees = Mathf.Clamp(
                frame.m_angleVelocity * VisualBankDegreesPerRadian,
                -MaximumVisualBankDegrees,
                MaximumVisualBankDegrees);
            frame.m_rotation = levelRotation
                               * Quaternion.AngleAxis(
                                   bankDegrees,
                                   Vector3.forward);
        }

        internal static void ApplyAuthoritativeLandingBank(
            ref Vehicle.Frame frame,
            Quaternion previousLevelRotation,
            Quaternion currentLevelRotation,
            uint elapsedSimulationFrames)
        {
            Vector3 previousForward =
                previousLevelRotation * Vector3.forward;
            Vector3 currentForward =
                currentLevelRotation * Vector3.forward;
            float signedYawRadians = Mathf.Atan2(
                Vector3.Cross(previousForward, currentForward).y,
                Mathf.Clamp(
                    Vector3.Dot(previousForward, currentForward),
                    -1f,
                    1f));
            float elapsed = Mathf.Max(1f, elapsedSimulationFrames);
            float targetAngularVelocity = Mathf.Clamp(
                -signedYawRadians * 2f / elapsed,
                -MaximumFlightAngularVelocity,
                MaximumFlightAngularVelocity);
            frame.m_angleVelocity = Mathf.MoveTowards(
                frame.m_angleVelocity,
                targetAngularVelocity,
                LandingAngularVelocityResponsePerFrame * elapsed);
            frame.m_rotation = currentLevelRotation;
            ApplyVisualBank(ref frame);
        }

        internal static Quaternion VisualBankRotation(Quaternion rotation)
        {
            Quaternion levelRotation = LevelFlightRotation(rotation);
            Vector3 actualUp = rotation * Vector3.up;
            Vector3 levelRight = levelRotation * Vector3.right;
            float bankDegrees = Mathf.Atan2(
                                    -Vector3.Dot(actualUp, levelRight),
                                    Vector3.Dot(actualUp, Vector3.up))
                                * Mathf.Rad2Deg;
            bankDegrees = Mathf.Clamp(
                bankDegrees,
                -MaximumVisualBankDegrees,
                MaximumVisualBankDegrees);
            return levelRotation
                   * Quaternion.AngleAxis(bankDegrees, Vector3.forward);
        }

        private static bool TryAdoptActiveRoadCar(ushort vehicleId, ref Vehicle data)
        {
            if (!NewFlightAdoptionAllowed)
                return false;

            PassengerCarAI ai = data.Info == null
                ? null
                : data.Info.m_vehicleAI as PassengerCarAI;
            if (ai == null
                || !CityAirMobilitySettings.Enabled
                || !CityAirMobilityVehicleRules.MayFly(data.Info))
            {
                _roadAdoptRejectConfiguration++;
                return false;
            }

            ushort driverId;
            uint citizenId;
            ushort targetBuilding;
            uint journeyToken;
            Vector3 destination;
            if (!TryResolveDestination(
                    ai,
                    vehicleId,
                    ref data,
                    out driverId,
                    out citizenId,
                    out targetBuilding,
                    out journeyToken,
                    out destination))
            {
                _roadAdoptRejectDestination++;
                return false;
            }

            if (AdoptedJourneyTokens[vehicleId] == journeyToken)
            {
                _roadAdoptRejectDuplicateJourney++;
                return false;
            }

            if (!VehicleWealthizerEligibilityBridge.MayCitizenFly(citizenId))
            {
                _roadAdoptRejectWealth++;
                return false;
            }

            Vector3 startPosition = data.GetLastFramePosition();
            Vector3 clearDestination;
            if (!CargoDroneDispatchContext
                    .TryResolveClearRoadMarginTargetPosition(
                    destination,
                    targetBuilding,
                    vehicleId,
                    ref data,
                    false,
                    out clearDestination))
            {
                _roadAdoptRejectLandingEndpoint++;
                return false;
            }
            destination = clearDestination;
            float flightDistance = Vector3.Distance(startPosition, destination);
            float plannedRoadDistance =
                GetPlannedRoadJourneyDistance(ref data, flightDistance);
            if (plannedRoadDistance
                < CityAirMobilitySettings.MinimumFlightDistance)
            {
                _roadAdoptRejectDistance++;
                return false;
            }
            if (!FlyingCarCollisionAvoidance.IsVerticalColumnClear(startPosition)
                || !FlyingCarCollisionAvoidance.IsVerticalColumnClear(destination))
            {
                _roadAdoptRejectColumn++;
                return false;
            }

            if (!FlyingCarFlightRegistry.TryBegin(vehicleId, ref data, destination))
            {
                _roadAdoptRejectReservation++;
                return false;
            }

            Vehicle.Flags originalFlags = data.m_flags;
            Vector4 originalTarget0 = data.m_targetPos0;
            Vector4 originalTarget1 = data.m_targetPos1;
            Vector4 originalTarget2 = data.m_targetPos2;
            Vector4 originalTarget3 = data.m_targetPos3;
            uint originalPath = data.m_path;
            Vehicle.Frame originalFrame0 = data.m_frame0;
            Vehicle.Frame originalFrame1 = data.m_frame1;
            Vehicle.Frame originalFrame2 = data.m_frame2;
            Vehicle.Frame originalFrame3 = data.m_frame3;
            Segment3 originalSegment = data.m_segment;

            try
            {
                _adapter.m_info = GetTakeoffProfile(data.Info);
                if (!_adapter.BeginFlight(vehicleId, ref data, startPosition, destination))
                    throw new InvalidOperationException("Native HelicopterAI declined flight initialization.");

                data.m_flags |= Vehicle.Flags.TakingOff;
                FlyingCarFlightRegistry
                    .ReassertTakeoffAnchorAfterInitialization(
                        vehicleId,
                        ref data);
            }
            catch (Exception exception)
            {
                _roadAdoptRejectNativeInitialization++;
                FlyingCarFlightRegistry.Clear(vehicleId);
                RestoreFailedAdoption(
                    vehicleId, ref data, originalFlags,
                    originalTarget0, originalTarget1,
                    originalTarget2, originalTarget3, originalPath,
                    originalFrame0, originalFrame1,
                    originalFrame2, originalFrame3, originalSegment);
                Debug.LogError("[CityAirMobility] Active-road adoption rolled back for vehicle="
                               + vehicleId + ": " + exception.Message);
                return false;
            }

            AdoptedJourneyTokens[vehicleId] = journeyToken;
            CommitFlightPathReplacement(ref data, ref originalPath);
            FlightSessionStatistics.Record(
                FlightSessionCategory.Passenger);
            CityAirMobilityDiagnostics.Advanced("[CityAirMobility] Adopted active road vehicle=" + vehicleId
                      + " prefab=" + data.Info.name
                      + " driver=" + driverId
                      + " targetBuilding=" + targetBuilding
                      + " plannedRoadDistance="
                      + plannedRoadDistance.ToString("0")
                      + " flightDistance="
                      + flightDistance.ToString("0") + ".");
            return true;
        }

        private static void ResetRoadAdoptionDiagnostics()
        {
            _roadAdoptRejectConfiguration = 0;
            _roadAdoptRejectDestination = 0;
            _roadAdoptRejectDuplicateJourney = 0;
            _roadAdoptRejectWealth = 0;
            _roadAdoptRejectDistance = 0;
            _roadAdoptRejectLandingEndpoint = 0;
            _roadAdoptRejectColumn = 0;
            _roadAdoptRejectReservation = 0;
            _roadAdoptRejectNativeInitialization = 0;
        }

        private static bool TryAdoptActiveHearse(
            ushort vehicleId,
            ref Vehicle data)
        {
            if (!NewFlightAdoptionAllowed)
                return false;

            HearseAI ai = data.Info == null
                ? null
                : data.Info.m_vehicleAI as HearseAI;
            if (ai == null
                || !CityAirMobilitySettings.AllowHearses
                || !CityAirMobilityVehicleRules.MayFly(data.Info))
                return false;

            ushort targetBuilding;
            uint journeyToken;
            Vector3 destination;
            if (!TryResolveServiceDestination(
                    vehicleId,
                    ref data,
                    out targetBuilding,
                    out journeyToken,
                    out destination))
            {
                return false;
            }

            if (AdoptedJourneyTokens[vehicleId] == journeyToken)
                return false;

            Vector3 startPosition = data.GetLastFramePosition();
            float flightDistance = Vector3.Distance(startPosition, destination);
            float plannedRoadDistance =
                GetPlannedRoadJourneyDistance(ref data, flightDistance);
            bool loadedReturn =
                (data.m_flags & Vehicle.Flags.GoingBack) != 0
                && data.m_sourceBuilding != 0
                && data.m_transferSize > 0;
            if (!loadedReturn
                && plannedRoadDistance < EmergencyServiceMinimumFlightDistance)
                return false;
            if (!FlyingCarCollisionAvoidance.IsVerticalColumnClear(startPosition)
                || !FlyingCarCollisionAvoidance.IsVerticalColumnClear(destination))
            {
                return false;
            }

            if (!FlyingCarFlightRegistry.TryBegin(vehicleId, ref data, destination))
                return false;

            Vehicle.Flags originalFlags = data.m_flags;
            Vector4 originalTarget0 = data.m_targetPos0;
            Vector4 originalTarget1 = data.m_targetPos1;
            Vector4 originalTarget2 = data.m_targetPos2;
            Vector4 originalTarget3 = data.m_targetPos3;
            uint originalPath = data.m_path;
            Vehicle.Frame originalFrame0 = data.m_frame0;
            Vehicle.Frame originalFrame1 = data.m_frame1;
            Vehicle.Frame originalFrame2 = data.m_frame2;
            Vehicle.Frame originalFrame3 = data.m_frame3;
            Segment3 originalSegment = data.m_segment;

            try
            {
                _adapter.m_info = GetTakeoffProfile(data.Info);
                if (!_adapter.BeginFlight(
                        vehicleId,
                        ref data,
                        startPosition,
                        destination))
                {
                    throw new InvalidOperationException(
                        "Native HelicopterAI declined hearse flight initialization.");
                }

                data.m_flags |= Vehicle.Flags.TakingOff;
                FlyingCarFlightRegistry
                    .ReassertTakeoffAnchorAfterInitialization(
                        vehicleId,
                        ref data);
            }
            catch (Exception exception)
            {
                FlyingCarFlightRegistry.Clear(vehicleId);
                RestoreFailedAdoption(
                    vehicleId, ref data, originalFlags,
                    originalTarget0, originalTarget1,
                    originalTarget2, originalTarget3, originalPath,
                    originalFrame0, originalFrame1,
                    originalFrame2, originalFrame3, originalSegment);
                Debug.LogError("[CityAirMobility] Hearse adoption rolled back for vehicle="
                               + vehicleId + ": " + exception.Message);
                return false;
            }

            AdoptedJourneyTokens[vehicleId] = journeyToken;
            CommitFlightPathReplacement(ref data, ref originalPath);
            ServiceFlightLifecycleDiagnostics.RecordAdoption(
                vehicleId,
                ref data,
                ServiceFlightCategory.Hearse,
                targetBuilding);
            FlightSessionStatistics.Record(
                FlightSessionCategory.Hearse);
            CityAirMobilityDiagnostics.Advanced("[CityAirMobility] Adopted active hearse=" + vehicleId
                      + " prefab=" + data.Info.name
                      + " sourceBuilding=" + data.m_sourceBuilding
                      + " targetBuilding=" + targetBuilding
                      + " transferSize=" + data.m_transferSize
                      + " plannedRoadDistance="
                      + plannedRoadDistance.ToString("0")
                      + " flightDistance="
                      + flightDistance.ToString("0")
                      + " goingBack="
                      + ((data.m_flags & Vehicle.Flags.GoingBack) != 0)
                      + ".");
            return true;
        }

        public static bool TryAdoptReadyHearseJourney(
            ushort vehicleId,
            ref Vehicle data)
        {
            if (vehicleId == 0)
                return false;

            bool loadedReturnReady =
                data.Info != null
                && data.Info.m_vehicleAI is HearseAI
                && data.m_sourceBuilding != 0
                && data.m_targetBuilding == 0
                && data.m_transferSize > 0
                && data.m_path != 0u
                && (data.m_flags & Vehicle.Flags.Leaving) != 0
                && (data.m_flags
                    & (Vehicle.Flags.Arriving
                       | Vehicle.Flags.WaitingLoading)) == 0;
            if (!loadedReturnReady)
            {
                return IsHearseCandidate(ref data)
                       && TryAdoptActiveHearse(vehicleId, ref data);
            }

            // HearseAI can finish native pickup without publishing the
            // GoingBack input required by HelicopterAI. Normalize it only at
            // vanilla's proven CanLeave boundary and only for this immediate
            // flight attempt. Failure restores the exact native flags and
            // leaves the road journey entirely to vanilla.
            Vehicle.Flags originalFlags = data.m_flags;
            data.m_flags |= Vehicle.Flags.GoingBack;
            if (TryAdoptActiveHearse(vehicleId, ref data))
                return true;
            data.m_flags = originalFlags;
            return false;
        }

        internal static bool RetainHearseAfterRejectedNativePathStart(
            ushort vehicleId,
            ref Vehicle data)
        {
            return ServiceFlightLifecycleDiagnostics
                .RetainAfterRejectedPathStart(
                    vehicleId,
                    ref data,
                    ServiceFlightCategory.Hearse);
        }

        internal static bool TryAdoptRetainedHearseReturnWhenReady(
            ushort vehicleId,
            ref Vehicle data)
        {
            if (!ServiceFlightLifecycleDiagnostics
                    .IsRejectedReturnReady(
                        vehicleId,
                        ref data,
                        ServiceFlightCategory.Hearse))
            {
                return false;
            }

            Vehicle.Flags originalFlags = data.m_flags;
            if (data.m_targetBuilding == 0
                && data.m_sourceBuilding != 0)
            {
                data.m_flags |= Vehicle.Flags.GoingBack;
            }
            if (TryAdoptActiveHearse(vehicleId, ref data))
                return true;
            data.m_flags = originalFlags;
            return false;
        }

        private static bool TryAdoptActivePoliceCar(
            ushort vehicleId,
            ref Vehicle data)
        {
            if (!NewFlightAdoptionAllowed)
                return false;

            PoliceCarAI ai = data.Info == null
                ? null
                : data.Info.m_vehicleAI as PoliceCarAI;
            bool prisonerTransport =
                CityAirMobilityVehicleRules.IsPrisonerTransport(data.Info);
            bool allowed = prisonerTransport
                ? CityAirMobilitySettings.AllowPrisonerTransport
                : CityAirMobilitySettings.AllowPoliceCars;
            if (ai == null
                || !allowed
                || !CityAirMobilityVehicleRules.MayFly(data.Info))
                return false;

            ushort targetBuilding;
            uint journeyToken;
            Vector3 destination;
            if (!TryResolveServiceDestination(
                    vehicleId,
                    ref data,
                    out targetBuilding,
                    out journeyToken,
                    out destination))
            {
                return false;
            }

            if (AdoptedJourneyTokens[vehicleId] == journeyToken)
                return false;

            Vector3 startPosition = data.GetLastFramePosition();
            float flightDistance = Vector3.Distance(startPosition, destination);
            float plannedRoadDistance =
                GetPlannedRoadJourneyDistance(ref data, flightDistance);
            if (plannedRoadDistance < EmergencyServiceMinimumFlightDistance)
            {
                return false;
            }
            if (!FlyingCarCollisionAvoidance.IsVerticalColumnClear(startPosition)
                || !FlyingCarCollisionAvoidance.IsVerticalColumnClear(destination))
            {
                return false;
            }

            if (!FlyingCarFlightRegistry.TryBegin(vehicleId, ref data, destination))
                return false;

            Vehicle.Flags originalFlags = data.m_flags;
            Vector4 originalTarget0 = data.m_targetPos0;
            Vector4 originalTarget1 = data.m_targetPos1;
            Vector4 originalTarget2 = data.m_targetPos2;
            Vector4 originalTarget3 = data.m_targetPos3;
            uint originalPath = data.m_path;
            Vehicle.Frame originalFrame0 = data.m_frame0;
            Vehicle.Frame originalFrame1 = data.m_frame1;
            Vehicle.Frame originalFrame2 = data.m_frame2;
            Vehicle.Frame originalFrame3 = data.m_frame3;
            Segment3 originalSegment = data.m_segment;

            try
            {
                _adapter.m_info = GetTakeoffProfile(data.Info);
                if (!_adapter.BeginFlight(
                        vehicleId,
                        ref data,
                        startPosition,
                        destination))
                {
                    throw new InvalidOperationException(
                        "Native HelicopterAI declined "
                        + (prisonerTransport
                            ? "prisoner-transport"
                            : "police-car")
                        + " flight initialization.");
                }

                data.m_flags |= Vehicle.Flags.TakingOff;
                FlyingCarFlightRegistry
                    .ReassertTakeoffAnchorAfterInitialization(
                        vehicleId,
                        ref data);
            }
            catch (Exception exception)
            {
                FlyingCarFlightRegistry.Clear(vehicleId);
                RestoreFailedAdoption(
                    vehicleId, ref data, originalFlags,
                    originalTarget0, originalTarget1,
                    originalTarget2, originalTarget3, originalPath,
                    originalFrame0, originalFrame1,
                    originalFrame2, originalFrame3, originalSegment);
                Debug.LogError("[CityAirMobility] "
                               + (prisonerTransport
                                   ? "Prisoner-transport"
                                   : "Police-car")
                               + " adoption rolled back for vehicle="
                               + vehicleId + ": " + exception.Message);
                return false;
            }

            AdoptedJourneyTokens[vehicleId] = journeyToken;
            CommitFlightPathReplacement(ref data, ref originalPath);
            FlightSessionStatistics.Record(
                prisonerTransport
                    ? FlightSessionCategory.PrisonerTransport
                    : FlightSessionCategory.Police);
            CityAirMobilityDiagnostics.Advanced("[CityAirMobility] Adopted active "
                      + (prisonerTransport
                          ? "prisoner transport"
                          : "police car")
                      + "=" + vehicleId
                      + " prefab=" + data.Info.name
                      + " sourceBuilding=" + data.m_sourceBuilding
                      + " targetBuilding=" + targetBuilding
                      + " transferSize=" + data.m_transferSize
                      + " plannedRoadDistance="
                      + plannedRoadDistance.ToString("0")
                      + " flightDistance="
                      + flightDistance.ToString("0")
                      + " goingBack="
                      + ((data.m_flags & Vehicle.Flags.GoingBack) != 0)
                      + " emergency="
                      + ((data.m_flags
                          & (Vehicle.Flags.Emergency1
                             | Vehicle.Flags.Emergency2)) != 0)
                      + ".");
            return true;
        }

        internal static float GetPlannedRoadJourneyDistance(
            ref Vehicle data,
            float directDistance)
        {
            PathManager manager = PathManager.instance;
            uint pathId = data.m_path;
            if (manager == null
                || pathId == 0u
                || pathId >= (uint)manager.m_pathUnits.m_buffer.Length)
            {
                return directDistance;
            }

            ref PathUnit path =
                ref manager.m_pathUnits.m_buffer[(int)pathId];
            if ((path.m_pathFindFlags & PathUnit.FLAG_READY) == 0
                || (path.m_pathFindFlags & PathUnit.FLAG_FAILED) != 0)
            {
                return directDistance;
            }

            float plannedDistance = path.m_length;
            if (float.IsNaN(plannedDistance)
                || float.IsInfinity(plannedDistance)
                || plannedDistance <= 0f)
            {
                return directDistance;
            }

            // A road route cannot be shorter than its endpoint chord. Keeping
            // the larger value also protects eligibility if another path
            // manager publishes only the current path-unit remainder.
            return Mathf.Max(directDistance, plannedDistance);
        }

        private static bool TryResolveDestination(
            PassengerCarAI ai,
            ushort vehicleId,
            ref Vehicle data,
            out ushort driverId,
            out uint citizenId,
            out ushort targetBuilding,
            out uint journeyToken,
            out Vector3 destination)
        {
            driverId = 0;
            citizenId = 0u;
            targetBuilding = 0;
            journeyToken = 0u;
            destination = Vector3.zero;

            CitizenManager citizenManager = CitizenManager.instance;
            BuildingManager buildingManager = BuildingManager.instance;
            if (DriverInstanceGetter == null
                || citizenManager == null
                || buildingManager == null)
            {
                return false;
            }

            driverId = DriverInstanceGetter(ai, vehicleId, ref data);
            int citizenLimit = CityAirMobilityCapacity.GetUShortBufferLimit(
                citizenManager.m_instances.m_size,
                citizenManager.m_instances.m_buffer.Length);
            if (driverId == 0 || driverId >= citizenLimit)
                return false;

            ref CitizenInstance driver = ref citizenManager.m_instances.m_buffer[driverId];
            if ((driver.m_flags & CitizenInstance.Flags.Created) == 0
                || (driver.m_flags & CitizenInstance.Flags.TargetIsNode) != 0)
            {
                return false;
            }

            citizenId = driver.m_citizen;
            if (citizenId == 0u)
                return false;

            targetBuilding = driver.m_targetBuilding;
            int buildingLimit = CityAirMobilityCapacity.GetUShortBufferLimit(
                buildingManager.m_buildings.m_size,
                buildingManager.m_buildings.m_buffer.Length);
            if (targetBuilding == 0 || targetBuilding >= buildingLimit)
                return false;

            ref Building building = ref buildingManager.m_buildings.m_buffer[targetBuilding];
            BuildingAI buildingAi = building.Info == null ? null : building.Info.m_buildingAI;
            if (buildingAi == null)
                return false;

            Randomizer randomizer = new Randomizer(vehicleId);
            Vector3 ignoredFacingPoint;
            buildingAi.CalculateUnspawnPosition(
                targetBuilding,
                ref building,
                ref randomizer,
                data.Info,
                out destination,
                out ignoredFacingPoint);
            if (destination == Vector3.zero)
                return false;

            journeyToken = data.m_citizenUnits
                           ^ ((uint)driverId << 16)
                           ^ targetBuilding;
            if (journeyToken == 0u)
                journeyToken = 1u;
            return true;
        }

        private static bool TryResolveServiceDestination(
            ushort vehicleId,
            ref Vehicle data,
            out ushort targetBuilding,
            out uint journeyToken,
            out Vector3 destination)
        {
            return TryResolveServiceDestination(
                vehicleId,
                ref data,
                out targetBuilding,
                out journeyToken,
                out destination,
                true,
                false,
                Vector3.zero);
        }

        private static bool TryResolveServiceDestination(
            ushort vehicleId,
            ref Vehicle data,
            out ushort targetBuilding,
            out uint journeyToken,
            out Vector3 destination,
            bool requireImmediateGroundClearance,
            bool hasPreferredDestination,
            Vector3 preferredDestination)
        {
            bool goingBack =
                (data.m_flags & Vehicle.Flags.GoingBack) != 0;
            targetBuilding = goingBack
                ? data.m_sourceBuilding
                : data.m_targetBuilding;
            journeyToken = 0u;
            destination = Vector3.zero;

            BuildingManager buildingManager = BuildingManager.instance;
            int buildingLimit = buildingManager == null
                ? 0
                : CityAirMobilityCapacity.GetUShortBufferLimit(
                    buildingManager.m_buildings.m_size,
                    buildingManager.m_buildings.m_buffer.Length);
            if (targetBuilding == 0
                || buildingManager == null
                || targetBuilding >= buildingLimit)
            {
                return false;
            }

            ref Building building =
                ref buildingManager.m_buildings.m_buffer[targetBuilding];
            BuildingAI buildingAi = building.Info == null
                ? null
                : building.Info.m_buildingAI;
            if (buildingAi == null)
                return false;

            Randomizer randomizer = new Randomizer(vehicleId);
            Vector3 buildingFacingTarget;
            buildingAi.CalculateUnspawnPosition(
                targetBuilding,
                ref building,
                ref randomizer,
                data.Info,
                out destination,
                out buildingFacingTarget);
            if (destination == Vector3.zero)
                return false;
            Vector3 clearDestination;
            bool resolved = hasPreferredDestination
                ? CargoDroneDispatchContext
                    .TryRetainOrResolveRoadMarginTargetPosition(
                        destination,
                        targetBuilding,
                        vehicleId,
                        ref data,
                        preferredDestination,
                        out clearDestination)
                : CargoDroneDispatchContext
                    .TryResolveServiceLandingZoneTargetPosition(
                        destination,
                        targetBuilding,
                        vehicleId,
                        ref data,
                        requireImmediateGroundClearance,
                        out clearDestination);
            if (!resolved)
            {
                return false;
            }
            destination = clearDestination;

            // A path ID identifies one transient road-path instance, not the
            // service assignment. Landing creates a fresh short road path, so
            // including m_path here allowed CAM to adopt the same outbound leg
            // repeatedly. Keep one stable token for the outbound assignment
            // and a distinct token for its native GoingBack return journey.
            journeyToken = CreateServiceJourneyToken(
                data.m_sourceBuilding,
                targetBuilding,
                goingBack);
            if (journeyToken == 0u)
                journeyToken = 1u;
            return true;
        }

        private static uint CreateServiceJourneyToken(
            ushort sourceBuilding,
            ushort targetBuilding,
            bool goingBack)
        {
            unchecked
            {
                uint token = 2166136261u;
                token = (token ^ sourceBuilding) * 16777619u;
                token = (token ^ targetBuilding) * 16777619u;
                token = (token ^ (goingBack ? 1u : 0u)) * 16777619u;
                return token;
            }
        }

        internal static VehicleInfo GetFlightProfile(VehicleInfo source, Vehicle.Flags flags)
        {
            if (_transitionProfile != null && _cruiseProfile != null
                && _cancellationProfile != null)
                return SelectFlightProfile(flags);
            if (source == null)
                return null;

            try
            {
                _transitionProfile = CreateFlightProfile(
                    source,
                    "City Air Mobility Transition Profile",
                    TransitionAcceleration,
                    TransitionMaximumSpeed,
                    out _transitionProfileRoot);
                _cruiseProfile = CreateFlightProfile(
                    source,
                    "City Air Mobility 150 kmh Cruise Profile",
                    CruiseAcceleration,
                    CruiseMaximumSpeed,
                    out _cruiseProfileRoot);
                _cancellationProfile = CreateFlightProfile(
                    source, "City Air Mobility 600 mph Cancellation Profile",
                    CruiseAcceleration,
                    FlyingCarFlightRegistry.CancellationFrameSpeed,
                    out _cancellationProfileRoot);
                if (_transitionProfile == null || _cruiseProfile == null
                    || _cancellationProfile == null)
                    throw new InvalidOperationException("A required phase profile was not created.");

                Debug.Log("[CityAirMobility] Immutable flight profiles initialized:"
                          + " takeoffAcceleration=2.50"
                          + " takeoffFrameSpeed=6.67 (25 units/second)"
                          + " authoritativeLandingSpeed=25.00"
                          + " cruiseAcceleration=2.50"
                          + " cruiseSpeed=18.75 (150 km/h).");
                return SelectFlightProfile(flags);
            }
            catch (Exception exception)
            {
                Debug.LogError("[CityAirMobility] Immutable flight profile creation failed;"
                               + " using source dynamics: "
                               + exception.Message);
                DestroyFlightProfiles();
                return source;
            }
        }

        internal static VehicleInfo GetCancellationFlightProfile(
            VehicleInfo source, Vehicle.Flags flags)
        {
            VehicleInfo normal = GetFlightProfile(source, flags);
            if ((flags & (Vehicle.Flags.TakingOff | Vehicle.Flags.Landing)) != 0
                || source == null)
                return normal;
            return _cancellationProfile ?? normal;
        }

        internal static VehicleInfo GetTakeoffProfile(VehicleInfo source)
        {
            return GetFlightProfile(source, Vehicle.Flags.TakingOff);
        }

        private static VehicleInfo CreateFlightProfile(
            VehicleInfo source,
            string name,
            float acceleration,
            float maximumSpeed,
            out GameObject root)
        {
            root = UnityEngine.Object.Instantiate(source.gameObject) as GameObject;
            if (root == null)
                return null;

            root.name = name;
            root.hideFlags = HideFlags.HideAndDontSave;
            UnityEngine.Object.DontDestroyOnLoad(root);
            VehicleInfo profile = root.GetComponent<VehicleInfo>();
            if (profile == null)
            {
                UnityEngine.Object.Destroy(root);
                root = null;
                return null;
            }

            profile.m_acceleration = acceleration;
            profile.m_maxSpeed = maximumSpeed;
            profile.m_vehicleAI = _adapter;
            root.SetActive(false);
            return profile;
        }

        private static VehicleInfo SelectFlightProfile(Vehicle.Flags flags)
        {
            const Vehicle.Flags transitionFlags =
                Vehicle.Flags.TakingOff | Vehicle.Flags.Landing;
            // Native HelicopterAI can publish established horizontal flight
            // without retaining the Flying flag. Only explicit endpoint
            // transitions may use the deliberately slow transition profile.
            return (flags & transitionFlags) != 0
                ? _transitionProfile
                : _cruiseProfile;
        }

        private static void DestroyFlightProfiles()
        {
            if (_transitionProfileRoot != null)
                UnityEngine.Object.Destroy(_transitionProfileRoot);
            if (_cruiseProfileRoot != null)
                UnityEngine.Object.Destroy(_cruiseProfileRoot);
            if (_cancellationProfileRoot != null)
                UnityEngine.Object.Destroy(_cancellationProfileRoot);
            _cancellationProfileRoot = null;
            _cancellationProfile = null;
            _transitionProfileRoot = null;
            _cruiseProfileRoot = null;
            _transitionProfile = null;
            _cruiseProfile = null;
        }

        private static void ConfirmCruiseSpeed(ushort vehicleId, ref Vehicle data)
        {
            if (_cruiseSpeedConfirmed || (data.m_flags & Vehicle.Flags.Flying) == 0)
                return;

            float velocity = data.GetLastFrameVelocity().magnitude;
            if (velocity < CruiseMaximumSpeed * 0.98f)
                return;

            _cruiseSpeedConfirmed = true;
            CityAirMobilityDiagnostics.Advanced("[CityAirMobility] Cruise speed confirmed for vehicle=" + vehicleId
                      + " velocity=" + (velocity * KilometresPerHourPerVelocityUnit).ToString("0")
                      + " km/h target=150 km/h.");
        }

        private static bool IsSpawnedPassengerCar(ref Vehicle data)
        {
            return (data.m_flags & (Vehicle.Flags.Created | Vehicle.Flags.Spawned))
                   == (Vehicle.Flags.Created | Vehicle.Flags.Spawned)
                   && data.Info != null
                   && data.Info.m_vehicleAI is PassengerCarAI;
        }

        private static void ApplyEmergencyServicePresentation(
            ref Vehicle data,
            ref Vehicle.Frame frameData)
        {
            if (data.Info == null)
                return;

            if (!(data.Info.m_vehicleAI is PoliceCarAI))
            {
                return;
            }
            if ((data.m_flags
                 & (Vehicle.Flags.Emergency1 | Vehicle.Flags.Emergency2)) == 0)
            {
                return;
            }

            frameData.m_blinkState = 10f;
        }

        private static bool IsSpawnedPoliceCar(ref Vehicle data)
        {
            return (data.m_flags & (Vehicle.Flags.Created | Vehicle.Flags.Spawned))
                   == (Vehicle.Flags.Created | Vehicle.Flags.Spawned)
                   && data.Info != null
                   && data.Info.m_vehicleAI is PoliceCarAI
                   && !CityAirMobilityVehicleRules.IsPrisonerTransport(
                       data.Info);
        }

        private static bool IsSpawnedHearse(ref Vehicle data)
        {
            return (data.m_flags & (Vehicle.Flags.Created | Vehicle.Flags.Spawned))
                   == (Vehicle.Flags.Created | Vehicle.Flags.Spawned)
                   && data.Info != null
                   && data.Info.m_vehicleAI is HearseAI;
        }

        private static bool IsSpawnedPrisonerTransport(ref Vehicle data)
        {
            return CityAirMobilityFeatures.AfterDarkAvailable
                   && (data.m_flags
                       & (Vehicle.Flags.Created | Vehicle.Flags.Spawned))
                   == (Vehicle.Flags.Created | Vehicle.Flags.Spawned)
                   && CityAirMobilityVehicleRules.IsPrisonerTransport(
                       data.Info);
        }

        private static bool IsRoadCandidate(ref Vehicle data)
        {
            const Vehicle.Flags blocked = Vehicle.Flags.Deleted
                                          | Vehicle.Flags.WaitingPath
                                          | Vehicle.Flags.Stopped
                                          | Vehicle.Flags.TakingOff
                                          | Vehicle.Flags.Flying
                                          | Vehicle.Flags.Landing
                                          | Vehicle.Flags.WaitingSpace
                                          | Vehicle.Flags.Parking
                                          | Vehicle.Flags.Emergency1
                                          | Vehicle.Flags.Emergency2;
            return IsSpawnedPassengerCar(ref data)
                   && CityAirMobilityVehicleRules.MayFly(data.Info)
                   && data.m_path != 0u
                   && data.m_citizenUnits != 0u
                   && (data.m_flags & blocked) == 0
                   && data.m_trailingVehicle == 0
                   && !IsMotorcycle(data.Info);
        }

        internal static bool IsMotorcycle(VehicleInfo info)
        {
            if (info == null)
                return false;

            string prefabName = info.name == null
                ? string.Empty
                : info.name.ToLowerInvariant();
            if (prefabName.Contains("motorcycle")
                || prefabName.Contains("motorbike")
                || prefabName.Contains("motor bike")
                || prefabName.Contains("scooter")
                || prefabName.Contains("dirtbike")
                || prefabName.Contains("dirt bike")
                || prefabName.Contains("chopper"))
            {
                return true;
            }

            VehicleInfoGen generated = info.m_generatedInfo;
            return generated != null
                   && generated.m_size.x <= 1.35f
                   && generated.m_size.z <= 3.5f
                   && Mathf.Abs(info.m_leanMultiplier) > 0.01f;
        }

        private static bool IsPoliceCarCandidate(ref Vehicle data)
        {
            return CityAirMobilitySettings.AllowPoliceCars
                   && IsSpawnedPoliceCar(ref data)
                   && CityAirMobilityVehicleRules.MayFly(data.Info)
                   && data.m_path != 0u
                   && (data.m_targetBuilding != 0
                       || ((data.m_flags & Vehicle.Flags.GoingBack) != 0
                           && data.m_sourceBuilding != 0))
                   && (data.m_flags & ServiceFlightBlockedFlags) == 0
                   && data.m_trailingVehicle == 0;
        }

        private static bool IsHearseCandidate(ref Vehicle data)
        {
            return CityAirMobilitySettings.AllowHearses
                   && IsSpawnedHearse(ref data)
                   && CityAirMobilityVehicleRules.MayFly(data.Info)
                   && data.m_path != 0u
                   && (data.m_targetBuilding != 0
                       || ((data.m_flags & Vehicle.Flags.GoingBack) != 0
                           && data.m_sourceBuilding != 0))
                   && (data.m_flags & ServiceFlightBlockedFlags) == 0
                   && data.m_trailingVehicle == 0;
        }

        private static bool IsPrisonerTransportCandidate(ref Vehicle data)
        {
            return CityAirMobilitySettings.AllowPrisonerTransport
                   && IsSpawnedPrisonerTransport(ref data)
                   && CityAirMobilityVehicleRules.MayFly(data.Info)
                   && data.m_path != 0u
                   && (data.m_targetBuilding != 0
                       || ((data.m_flags & Vehicle.Flags.GoingBack) != 0
                           && data.m_sourceBuilding != 0))
                   && (data.m_flags & ServiceFlightBlockedFlags) == 0
                   && data.m_trailingVehicle == 0;
        }

        private static void HoldAtLanding(ref Vehicle data)
        {
            RestoreFlightFlags(ref data);
            StabilizeLandingHandoff(ref data);
            data.m_targetPos0 = data.GetLastFramePosition();
            data.m_targetPos1 = data.m_targetPos0;
            data.m_targetPos2 = data.m_targetPos0;
            data.m_targetPos3 = data.m_targetPos0;
        }

        internal static void HoldAtCurrentAirbornePose(ref Vehicle data)
        {
            Vehicle.Frame frame = data.GetLastFrameData();
            frame.m_velocity = Vector3.zero;
            frame.m_swayVelocity = Vector3.zero;
            frame.m_angleVelocity = 0f;
            frame.m_steerAngle = 0f;
            data.SetFrameData(
                SimulationManager.instance.m_currentFrameIndex,
                frame);
            data.m_targetPos0 = frame.m_position;
            data.m_targetPos1 = data.m_targetPos0;
            data.m_targetPos2 = data.m_targetPos0;
            data.m_targetPos3 = data.m_targetPos0;
        }

        internal static void StabilizeLandingHandoff(ref Vehicle data)
        {
            Vehicle.Frame frame = data.GetLastFrameData();
            frame.m_velocity = Vector3.zero;
            frame.m_swayVelocity = Vector3.zero;
            frame.m_rotation = LevelFlightRotation(frame.m_rotation);
            frame.m_swayPosition = Vector3.zero;
            frame.m_angleVelocity = 0f;
            frame.m_steerAngle = 0f;
            data.m_frame0 = frame;
            data.m_frame1 = frame;
            data.m_frame2 = frame;
            data.m_frame3 = frame;

            float halfLength = 0.5f;
            if (data.Info != null && data.Info.m_generatedInfo != null)
            {
                halfLength = Mathf.Max(
                    halfLength,
                    data.Info.m_generatedInfo.m_size.z * 0.5f);
            }
            Vector3 extent = frame.m_rotation
                             * new Vector3(0f, 0f, halfLength);
            data.m_segment.a = frame.m_position - extent;
            data.m_segment.b = frame.m_position + extent;
        }

        internal static void HoldForLandingClearance(ref Vehicle data)
        {
            Vehicle.Frame frame = data.GetLastFrameData();
            frame.m_velocity = Vector3.zero;
            frame.m_swayVelocity = Vector3.zero;
            frame.m_rotation = LevelFlightRotation(frame.m_rotation);
            frame.m_swayPosition.x = 0f;
            frame.m_swayPosition.z = 0f;
            SimulationManager simulation = SimulationManager.instance;
            if (simulation != null)
                data.SetFrameData(simulation.m_currentFrameIndex, frame);
        }

        internal static bool IsLandingPositionClear(
            ushort landingVehicleId,
            Vector3 landingPosition)
        {
            VehicleManager manager = VehicleManager.instance;
            if (manager == null)
                return false;
            int vehicleLimit = CityAirMobilityCapacity.GetUShortBufferLimit(
                manager.m_vehicles.m_size,
                manager.m_vehicles.m_buffer.Length);
            if (vehicleLimit <= 1)
                return false;
            if (landingVehicleId == 0 || landingVehicleId >= vehicleLimit)
                return false;

            ref Vehicle landingVehicle =
                ref manager.m_vehicles.m_buffer[landingVehicleId];
            Quaternion ignored;
            return TryResolveClearLandingYaw(
                landingVehicleId,
                ref landingVehicle,
                landingPosition,
                out ignored);
        }

        internal static bool TryResolveClearLandingYaw(
            ushort landingVehicleId,
            ref Vehicle landingVehicle,
            Vector3 landingPosition,
            out Quaternion clearRotation)
        {
            clearRotation = LevelFlightRotation(
                landingVehicle.GetLastFrameData().m_rotation);
            VehicleManager manager = VehicleManager.instance;
            if (manager == null || landingVehicleId == 0)
                return false;
            int vehicleLimit = CityAirMobilityCapacity.GetUShortBufferLimit(
                manager.m_vehicles.m_size,
                manager.m_vehicles.m_buffer.Length);
            if (landingVehicleId >= vehicleLimit)
                return false;

            float initialYaw = clearRotation.eulerAngles.y;
            uint blockedYawMask = 0u;
            CargoDroneController.AccumulateGroundTouchdownBlockedYawMask(
                landingVehicleId,
                ref landingVehicle,
                landingPosition,
                initialYaw,
                LandingYawIncrementDegrees,
                LandingYawCandidateCount,
                ref blockedYawMask);
            AccumulateLandingGridBlockedYawMask(
                manager,
                vehicleLimit,
                landingVehicleId,
                ref landingVehicle,
                landingPosition,
                initialYaw,
                false,
                ref blockedYawMask);
            AccumulateLandingGridBlockedYawMask(
                manager,
                vehicleLimit,
                landingVehicleId,
                ref landingVehicle,
                landingPosition,
                initialYaw,
                true,
                ref blockedYawMask);
            for (int step = 0; step < LandingYawCandidateCount; step++)
            {
                if ((blockedYawMask & (1u << step)) != 0u)
                    continue;
                Quaternion candidate = Quaternion.Euler(
                    0f,
                    initialYaw + step * LandingYawIncrementDegrees,
                    0f);
                clearRotation = candidate;
                return true;
            }
            return false;
        }

        internal static void ApplyLandingYawAtColumn(
            ref Vehicle data,
            Vector3 landingPosition,
            Quaternion rotation)
        {
            Vehicle.Frame frame = data.GetLastFrameData();
            float deltaX = frame.m_position.x - landingPosition.x;
            float deltaZ = frame.m_position.z - landingPosition.z;
            if (deltaX * deltaX + deltaZ * deltaZ
                > LandingColumnYawApplyTolerance
                  * LandingColumnYawApplyTolerance)
            {
                return;
            }
            frame.m_rotation = rotation;
            SimulationManager simulation = SimulationManager.instance;
            if (simulation != null)
                data.SetFrameData(simulation.m_currentFrameIndex, frame);
        }

        internal static bool IsGroundPositionClear(
            ushort vehicleId,
            Vector3 position)
        {
            return IsLandingPositionClear(vehicleId, position);
        }

        internal static bool IsFinalDescentAreaClear(
            ushort landingVehicleId,
            Vector3 landingPosition)
        {
            VehicleManager manager = VehicleManager.instance;
            if (manager == null)
                return false;
            int vehicleLimit = CityAirMobilityCapacity.GetUShortBufferLimit(
                manager.m_vehicles.m_size,
                manager.m_vehicles.m_buffer.Length);
            if (vehicleLimit <= 1)
                return false;

            return IsFinalDescentGridClear(
                       manager,
                       vehicleLimit,
                       landingVehicleId,
                       landingPosition,
                       false)
                   && IsFinalDescentGridClear(
                       manager,
                       vehicleLimit,
                       landingVehicleId,
                       landingPosition,
                       true);
        }

        private static bool IsFinalDescentGridClear(
            VehicleManager manager,
            int vehicleLimit,
            ushort landingVehicleId,
            Vector3 landingPosition,
            bool large)
        {
            float cellSize = large ? VehicleGridCellSize : 32f;
            float halfExtent = large ? VehicleGridHalfExtent : 270f;
            int resolution = large ? VehicleGridResolution : 540;
            int minX = Mathf.Max(
                (int)((landingPosition.x - FinalDescentSeparationRadius)
                      / cellSize + halfExtent),
                0);
            int minZ = Mathf.Max(
                (int)((landingPosition.z - FinalDescentSeparationRadius)
                      / cellSize + halfExtent),
                0);
            int maxX = Mathf.Min(
                (int)((landingPosition.x + FinalDescentSeparationRadius)
                      / cellSize + halfExtent),
                resolution - 1);
            int maxZ = Mathf.Min(
                (int)((landingPosition.z + FinalDescentSeparationRadius)
                      / cellSize + halfExtent),
                resolution - 1);
            float separationSqr =
                FinalDescentSeparationRadius
                * FinalDescentSeparationRadius;

            for (int z = minZ; z <= maxZ; z++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    ushort vehicleId = large
                        ? manager.m_vehicleGrid2[z * resolution + x]
                        : manager.m_vehicleGrid[z * resolution + x];
                    int guard = 0;
                    while (vehicleId != 0)
                    {
                        if (vehicleId >= vehicleLimit)
                        {
                            Debug.LogError(
                                "[CityAirMobility] Invalid vehicle grid ID"
                                + " detected while serializing final descent.");
                            return false;
                        }

                        ref Vehicle other =
                            ref manager.m_vehicles.m_buffer[vehicleId];
                        if (vehicleId != landingVehicleId)
                        {
                            Vector3 otherAnchor;
                            if (FlyingCarFlightRegistry
                                    .IsObservedFinalDescent(
                                        vehicleId,
                                        ref other,
                                        out otherAnchor))
                            {
                                float deltaX =
                                    otherAnchor.x - landingPosition.x;
                                float deltaZ =
                                    otherAnchor.z - landingPosition.z;
                                if (deltaX * deltaX + deltaZ * deltaZ
                                    < separationSqr)
                                {
                                    return false;
                                }
                            }
                        }

                        vehicleId = other.m_nextGridVehicle;
                        guard++;
                        if (guard > vehicleLimit)
                        {
                            Debug.LogError(
                                "[CityAirMobility] Invalid vehicle grid list"
                                + " detected while serializing final descent.");
                            return false;
                        }
                    }
                }
            }

            return true;
        }

        internal static bool IsPassengerTrafficStepPositionClear(
            ushort vehicleId,
            Vector3 position)
        {
            VehicleManager manager = VehicleManager.instance;
            if (manager == null || vehicleId == 0)
                return false;
            int vehicleLimit = CityAirMobilityCapacity.GetUShortBufferLimit(
                manager.m_vehicles.m_size,
                manager.m_vehicles.m_buffer.Length);
            if (vehicleId >= vehicleLimit)
                return false;
            ref Vehicle vehicle =
                ref manager.m_vehicles.m_buffer[vehicleId];
            Quaternion ignored;
            return TryResolveClearLandingYaw(
                vehicleId,
                ref vehicle,
                position,
                out ignored);
        }

        internal static bool TryMoveRoadLandingToAlternative(
            ushort vehicleId,
            ref Vehicle data,
            Vector3 currentLandingPosition)
        {
            if (!FlyingCarFlightRegistry.ShouldSearchLandingAlternative(
                    vehicleId,
                    ref data))
            {
                return false;
            }
            FlyingCarFlightRegistry.RecordLandingAlternativeSearch(
                vehicleId,
                ref data);

            Vector3 landingPosition;
            if (!PrimaryControlRoadLandingResolver.TryResolveAlternative(
                    vehicleId,
                    ref data,
                    currentLandingPosition,
                    out landingPosition)
                || !FlyingCarFlightRegistry.TryApplyPassengerTrafficStep(
                    vehicleId,
                    ref data,
                    landingPosition))
            {
                return false;
            }

            CityAirMobilityDiagnostics.Advanced(
                "[CityAirMobility] Road vehicle="
                + vehicleId
                + " moved its occupied touchdown to a clear compatible"
                + " lane or road margin from=" + currentLandingPosition
                + " to=" + landingPosition + ";"
                + " CAM will land there and return the unchanged journey"
                + " immediately to vanilla.");
            return true;
        }

        private static void AccumulateLandingGridBlockedYawMask(
            VehicleManager manager,
            int vehicleLimit,
            ushort landingVehicleId,
            ref Vehicle landingVehicle,
            Vector3 landingPosition,
            float initialYaw,
            bool large,
            ref uint blockedYawMask)
        {
            if (blockedYawMask == AllLandingYawCandidatesBlocked)
                return;
            float cellSize = large ? VehicleGridCellSize : 32f;
            float halfExtent = large ? VehicleGridHalfExtent : 270f;
            int resolution = large ? VehicleGridResolution : 540;
            float searchRadius = PassengerTrafficStepSearchRadius;
            int minX = Mathf.Max(
                (int)((landingPosition.x - searchRadius)
                      / cellSize + halfExtent),
                0);
            int minZ = Mathf.Max(
                (int)((landingPosition.z - searchRadius)
                      / cellSize + halfExtent),
                0);
            int maxX = Mathf.Min(
                (int)((landingPosition.x + searchRadius)
                      / cellSize + halfExtent),
                resolution - 1);
            int maxZ = Mathf.Min(
                (int)((landingPosition.z + searchRadius)
                      / cellSize + halfExtent),
                resolution - 1);
            for (int z = minZ; z <= maxZ; z++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    ushort vehicleId = large
                        ? manager.m_vehicleGrid2[z * resolution + x]
                        : manager.m_vehicleGrid[z * resolution + x];
                    int guard = 0;
                    while (vehicleId != 0)
                    {
                        if (vehicleId >= vehicleLimit)
                        {
                            Debug.LogError("[CityAirMobility] Invalid vehicle grid ID detected"
                                           + " while checking landing clearance.");
                            blockedYawMask = AllLandingYawCandidatesBlocked;
                            return;
                        }
                        if (vehicleId != landingVehicleId)
                        {
                            ref Vehicle other = ref manager.m_vehicles.m_buffer[vehicleId];
                            if ((other.m_flags & (Vehicle.Flags.Created | Vehicle.Flags.Spawned))
                                == (Vehicle.Flags.Created | Vehicle.Flags.Spawned))
                            {
                                Vector3 otherPosition = other.GetLastFramePosition();
                                float deltaX = otherPosition.x - landingPosition.x;
                                float deltaZ = otherPosition.z - landingPosition.z;
                                if (Mathf.Abs(
                                        otherPosition.y
                                        - landingPosition.y)
                                    < LandingOccupancyHeight)
                                {
                                    for (int step = 0;
                                         step < LandingYawCandidateCount;
                                         step++)
                                    {
                                        uint bit = 1u << step;
                                        if ((blockedYawMask & bit) != 0u)
                                            continue;
                                        Quaternion candidate =
                                            Quaternion.Euler(
                                                0f,
                                                initialYaw
                                                + step
                                                * LandingYawIncrementDegrees,
                                                0f);
                                        if (DoVehicleFootprintsOverlapForLanding(
                                                ref landingVehicle,
                                                landingPosition,
                                                candidate,
                                                ref other,
                                                otherPosition,
                                                PassengerTrafficStepBodyClearance))
                                        {
                                            blockedYawMask |= bit;
                                        }
                                    }
                                    if (blockedYawMask
                                        == AllLandingYawCandidatesBlocked)
                                    {
                                        return;
                                    }
                                }
                            }
                        }

                        vehicleId = manager.m_vehicles.m_buffer[vehicleId].m_nextGridVehicle;
                        guard++;
                        if (guard > vehicleLimit)
                        {
                            Debug.LogError("[CityAirMobility] Invalid vehicle grid list detected"
                                           + " while checking landing clearance.");
                            blockedYawMask = AllLandingYawCandidatesBlocked;
                            return;
                        }
                    }
                }
            }

        }

        internal static bool DoVehicleFootprintsOverlapForLanding(
            ref Vehicle first,
            Vector3 firstPosition,
            Quaternion firstRotation,
            ref Vehicle second,
            Vector3 secondPosition,
            float clearance)
        {
            float firstHalfWidth;
            float firstHalfLength;
            GetVehicleHorizontalHalfBounds(
                ref first,
                out firstHalfWidth,
                out firstHalfLength);
            float secondHalfWidth;
            float secondHalfLength;
            GetVehicleHorizontalHalfBounds(
                ref second,
                out secondHalfWidth,
                out secondHalfLength);
            Vector3 firstRight = firstRotation * Vector3.right;
            Vector3 firstForward = firstRotation * Vector3.forward;
            Quaternion secondRotation =
                second.GetLastFrameData().m_rotation;
            Vector3 secondRight = secondRotation * Vector3.right;
            Vector3 secondForward = secondRotation * Vector3.forward;
            NormalizeHorizontalAxis(ref firstRight, Vector3.right);
            NormalizeHorizontalAxis(ref firstForward, Vector3.forward);
            NormalizeHorizontalAxis(ref secondRight, Vector3.right);
            NormalizeHorizontalAxis(ref secondForward, Vector3.forward);
            Vector3 delta = secondPosition - firstPosition;
            delta.y = 0f;
            return OverlapsOnAxis(
                       delta,
                       firstRight,
                       firstRight,
                       firstForward,
                       firstHalfWidth,
                       firstHalfLength,
                       secondRight,
                       secondForward,
                       secondHalfWidth,
                       secondHalfLength,
                       clearance)
                   && OverlapsOnAxis(
                       delta,
                       firstForward,
                       firstRight,
                       firstForward,
                       firstHalfWidth,
                       firstHalfLength,
                       secondRight,
                       secondForward,
                       secondHalfWidth,
                       secondHalfLength,
                       clearance)
                   && OverlapsOnAxis(
                       delta,
                       secondRight,
                       firstRight,
                       firstForward,
                       firstHalfWidth,
                       firstHalfLength,
                       secondRight,
                       secondForward,
                       secondHalfWidth,
                       secondHalfLength,
                       clearance)
                   && OverlapsOnAxis(
                       delta,
                       secondForward,
                       firstRight,
                       firstForward,
                       firstHalfWidth,
                       firstHalfLength,
                       secondRight,
                       secondForward,
                       secondHalfWidth,
                       secondHalfLength,
                       clearance);
        }

        private static bool OverlapsOnAxis(
            Vector3 delta,
            Vector3 axis,
            Vector3 firstRight,
            Vector3 firstForward,
            float firstHalfWidth,
            float firstHalfLength,
            Vector3 secondRight,
            Vector3 secondForward,
            float secondHalfWidth,
            float secondHalfLength,
            float clearance)
        {
            float firstProjection =
                Mathf.Abs(Vector3.Dot(firstRight, axis)) * firstHalfWidth
                + Mathf.Abs(Vector3.Dot(firstForward, axis))
                * firstHalfLength;
            float secondProjection =
                Mathf.Abs(Vector3.Dot(secondRight, axis)) * secondHalfWidth
                + Mathf.Abs(Vector3.Dot(secondForward, axis))
                * secondHalfLength;
            return Mathf.Abs(Vector3.Dot(delta, axis))
                   < firstProjection + secondProjection + clearance;
        }

        private static void NormalizeHorizontalAxis(
            ref Vector3 axis,
            Vector3 fallback)
        {
            axis.y = 0f;
            if (axis.sqrMagnitude < 0.0001f)
                axis = fallback;
            else
                axis.Normalize();
        }

        private static void GetVehicleHorizontalHalfBounds(
            ref Vehicle data,
            out float halfWidth,
            out float halfLength)
        {
            VehicleInfoGen generated = data.Info == null
                ? null
                : data.Info.m_generatedInfo;
            halfWidth = generated == null
                ? 1.5f
                : Mathf.Max(0.5f, generated.m_size.x * 0.5f);
            halfLength = generated == null
                ? 3f
                : Mathf.Max(0.5f, generated.m_size.z * 0.5f);
        }

        internal static void RestoreFlightFlags(ref Vehicle data)
        {
            data.m_flags &= ~(Vehicle.Flags.TakingOff
                              | Vehicle.Flags.Flying
                              | Vehicle.Flags.Landing);
        }

        internal static void CommitFlightPathReplacement(
            ref Vehicle data,
            ref uint supersededPath)
        {
            data.m_path = 0u;
            uint releasedPath = supersededPath;
            supersededPath = 0u;
            if (releasedPath == 0u || PathManager.instance == null)
                return;

            try
            {
                PathManager.instance.ReleasePath(releasedPath);
            }
            catch (Exception exception)
            {
                Debug.LogWarning(
                    "[CityAirMobility] Native road path "
                    + releasedPath
                    + " could not be released after flight adoption; CAM"
                    + " retained the active flight and will not restore the"
                    + " invalidated path handle. "
                    + exception.Message);
            }
        }

        internal static void RestoreFailedAdoption(
            ushort vehicleId,
            ref Vehicle data,
            Vehicle.Flags originalFlags,
            Vector4 originalTarget0,
            Vector4 originalTarget1,
            Vector4 originalTarget2,
            Vector4 originalTarget3,
            uint originalPath,
            Vehicle.Frame originalFrame0,
            Vehicle.Frame originalFrame1,
            Vehicle.Frame originalFrame2,
            Vehicle.Frame originalFrame3,
            Segment3 originalSegment)
        {
            bool wasSpawned =
                (originalFlags & Vehicle.Flags.Spawned) != 0;
            try
            {
                if ((data.m_flags & Vehicle.Flags.Spawned) != 0)
                    data.Unspawn(vehicleId);
                data.m_flags = wasSpawned
                    ? originalFlags & ~Vehicle.Flags.Spawned
                    : originalFlags;
                data.m_targetPos0 = originalTarget0;
                data.m_targetPos1 = originalTarget1;
                data.m_targetPos2 = originalTarget2;
                data.m_targetPos3 = originalTarget3;
                data.m_path = originalPath;
                data.m_frame0 = originalFrame0;
                data.m_frame1 = originalFrame1;
                data.m_frame2 = originalFrame2;
                data.m_frame3 = originalFrame3;
                data.m_segment = originalSegment;
                if (wasSpawned)
                    data.Spawn(vehicleId);
            }
            catch (Exception exception)
            {
                Debug.LogError(
                    "[CityAirMobility] Exact failed-adoption rollback"
                    + " could not restore vehicle=" + vehicleId + ": "
                    + exception.Message);
            }
        }

        private static GetDriverInstanceDelegate CreateDriverInstanceGetter()
        {
            MethodInfo method = typeof(PassengerCarAI).GetMethod(
                "GetDriverInstance",
                BindingFlags.Instance | BindingFlags.NonPublic,
                null,
                new[] { typeof(ushort), typeof(Vehicle).MakeByRefType() },
                null);
            if (method == null)
                return null;
            return (GetDriverInstanceDelegate)Delegate.CreateDelegate(
                typeof(GetDriverInstanceDelegate),
                null,
                method);
        }

        private static PassengerStartPathFindDelegate
            CreatePassengerStartPathFindDelegate()
        {
            MethodInfo method = typeof(PassengerCarAI).GetMethod(
                "StartPathFind",
                BindingFlags.Instance
                | BindingFlags.Public
                | BindingFlags.NonPublic,
                null,
                new[] {
                    typeof(ushort),
                    typeof(Vehicle).MakeByRefType()
                },
                null);
            if (method == null)
                return null;
            return (PassengerStartPathFindDelegate)Delegate.CreateDelegate(
                typeof(PassengerStartPathFindDelegate),
                null,
                method);
        }

        private static HearseStartPathFindDelegate
            CreateHearseStartPathFindDelegate()
        {
            MethodInfo method = GetRoadStartPathFindMethod(typeof(HearseAI));
            return method == null
                ? null
                : (HearseStartPathFindDelegate)Delegate.CreateDelegate(
                    typeof(HearseStartPathFindDelegate),
                    null,
                    method);
        }

        private static PoliceStartPathFindDelegate
            CreatePoliceStartPathFindDelegate()
        {
            MethodInfo method = GetRoadStartPathFindMethod(typeof(PoliceCarAI));
            return method == null
                ? null
                : (PoliceStartPathFindDelegate)Delegate.CreateDelegate(
                    typeof(PoliceStartPathFindDelegate),
                    null,
                    method);
        }

        private static MethodInfo GetRoadStartPathFindMethod(Type aiType)
        {
            return aiType.GetMethod(
                "StartPathFind",
                BindingFlags.Instance
                | BindingFlags.Public
                | BindingFlags.NonPublic,
                null,
                new[] {
                    typeof(ushort),
                    typeof(Vehicle).MakeByRefType()
                },
                null);
        }

        private static bool RequestNativeGroundContinuation(
            VehicleAI roadAi,
            ushort vehicleId,
            ref Vehicle data)
        {
            PassengerCarAI passenger = roadAi as PassengerCarAI;
            if (passenger != null && PassengerStartPathFind != null)
                return PassengerStartPathFind(passenger, vehicleId, ref data);

            HearseAI hearse = roadAi as HearseAI;
            if (hearse != null && HearseStartPathFind != null)
                return HearseStartPathFind(hearse, vehicleId, ref data);

            PoliceCarAI police = roadAi as PoliceCarAI;
            return police != null
                   && PoliceStartPathFind != null
                   && PoliceStartPathFind(police, vehicleId, ref data);
        }

        private delegate ushort GetDriverInstanceDelegate(
            PassengerCarAI ai,
            ushort vehicleId,
            ref Vehicle data);

        private delegate bool PassengerStartPathFindDelegate(
            PassengerCarAI ai,
            ushort vehicleId,
            ref Vehicle data);

        private delegate bool HearseStartPathFindDelegate(
            HearseAI ai,
            ushort vehicleId,
            ref Vehicle data);

        private delegate bool PoliceStartPathFindDelegate(
            PoliceCarAI ai,
            ushort vehicleId,
            ref Vehicle data);
    }

    internal sealed class FlyingCarFlightAdapter : HelicopterAI
    {
        internal float GetEquivalentFlightHeight(
            ushort vehicleId,
            Vector3 startPosition,
            Vector3 endPosition)
        {
            return base.GetFlightHeight(
                vehicleId,
                startPosition,
                endPosition);
        }

        internal bool BeginFlight(
            ushort vehicleId,
            ref Vehicle data,
            Vector3 startPosition,
            Vector3 destination)
        {
            return base.StartPathFind(vehicleId, ref data, startPosition, destination);
        }

        internal void RunFlightStep(ushort vehicleId, ref Vehicle data, Vector3 physicsLodRefPos)
        {
            base.SimulationStep(vehicleId, ref data, physicsLodRefPos);
        }

        internal void UpdateFlightFrame(
            ushort vehicleId,
            ref Vehicle data,
            ref Vehicle.Frame frameData)
        {
            base.FrameDataUpdated(vehicleId, ref data, ref frameData);
        }

        protected override Vector4 GetTargetPos(
            ushort vehicleID,
            ref Vehicle vehicleData)
        {
            FlyingCarFlight flight;
            if (TryGetNativeCargoTarget(
                    vehicleID,
                    ref vehicleData,
                    out flight))
            {
                // The native cargo building remains the delivery owner, but
                // the helicopter route endpoint is CAM's validated roadside
                // margin. HelicopterAI owns the complete curved route to this
                // point; CAM does not rewrite its steering or frame output.
                Vector4 target = flight.CargoTouchdownPosition;
                target.w = 0f;
                return target;
            }

            return base.GetTargetPos(vehicleID, ref vehicleData);
        }

        public override void UpdateBuildingTargetPositions(
            ushort vehicleID,
            ref Vehicle vehicleData,
            Vector3 refPos,
            ushort leaderID,
            ref Vehicle leaderData,
            ref int index,
            float minSqrDistance)
        {
            // Preserve HelicopterAI's complete target/state update. Cargo
            // buildings are not helicopter facilities, however, so restore
            // the one validated route endpoint after vanilla temporarily
            // writes the building centre into targetPos0.
            base.UpdateBuildingTargetPositions(
                vehicleID,
                ref vehicleData,
                refPos,
                leaderID,
                ref leaderData,
                ref index,
                minSqrDistance);

            FlyingCarFlight flight;
            if (TryGetNativeCargoTarget(
                    vehicleID,
                    ref vehicleData,
                    out flight))
            {
                Vector4 target = flight.CargoTouchdownPosition;
                target.w = 0f;
                vehicleData.m_targetPos0 = target;
            }
        }

        internal Matrix4x4 CalculateFlightBodyMatrix(
            Vehicle.Flags flags,
            ref Vector3 position,
            ref Quaternion rotation,
            ref Vector3 scale,
            ref Vector3 swayPosition)
        {
            return base.CalculateBodyMatrix(
                flags,
                ref position,
                ref rotation,
                ref scale,
                ref swayPosition);
        }

        public override bool ArriveAtDestination(ushort vehicleID, ref Vehicle vehicleData)
        {
            FlyingCarFlightRegistry.MarkArrived(vehicleID, ref vehicleData);
            CityAirMobilityDiagnostics.Advanced("[CityAirMobility] Vehicle " + vehicleID + " completed its native flight leg.");
            return false;
        }

        private static bool TryGetNativeCargoTarget(
            ushort vehicleId,
            ref Vehicle data,
            out FlyingCarFlight flight)
        {
            flight = default(FlyingCarFlight);
            return FlyingCarFlightRegistry.TryGet(
                       vehicleId,
                       ref data,
                       out flight)
                   && flight.IsCargoDrone
                   && !flight.ForcedRecoveryLanding;
        }
    }

}
