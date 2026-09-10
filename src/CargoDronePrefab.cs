using System;
using System.Collections.Generic;
using System.Reflection;
using ColossalFramework;
using ColossalFramework.Globalization;
using ColossalFramework.Math;
using ColossalFramework.UI;
using UnityEngine;

namespace CityAirMobility
{
    internal struct CargoDroneDispatchIntent
    {
        public bool Eligible;
        public bool Consumed;
        public TransferManager.TransferReason Reason;
        public ushort SourceBuilding;
        public ushort TargetBuilding;
        public int Payload;
        public bool PriorityDelivery;
    }

    internal sealed class CargoDroneDispatchScope
    {
        public CargoDroneDispatchIntent Previous;
        public bool Closed;
    }

    internal struct CargoDroneDispatchSnapshot
    {
        public bool Allowed;
        public bool RecoveryMode;
        public int MaximumDrones;
        public int CreatedVehicles;
        public int VehicleRecordLimit;
        public int DedicatedVehicles;
        public int TransferScopes;
        public int EligibleScopes;
        public int CargoCreationChecks;
        public int Selected;
        public int RoadDispatchesReserved;
        public int RejectedDisabled;
        public int RejectedInvalidMatch;
        public int RejectedOutsideConnection;
        public int RejectedPayload;
        public int RejectedLocalPark;
        public int RejectedRecoveryMode;
        public int RejectedFleetCap;
        public int RejectedOfferDistance;
        public int RejectedNoEligibleContext;
        public int RejectedConsumedContext;
        public int RejectedReasonMismatch;
        public int RejectedPrefabUnavailable;
        public int RejectedBuildingUnavailable;
        public int RejectedSourceLaunch;
        public int RejectedTargetEndpoint;
        public int RejectedExactDistance;
        public int RejectedTargetLandingSearch;
        public int RejectedNativeFlightRuntime;
        public int TargetCandidateColumnReject;
        public int TargetCandidateGroundReject;
        public int TargetCandidateReservationReject;
    }

    internal static class CargoDronePriorityService
    {
        private const int StartupPriorityFrames = 128;
        private const Notification.Problem1 SupportedShortages =
            Notification.Problem1.NoFuel
            | Notification.Problem1.NoResources
            | Notification.Problem1.NoGoods
            | Notification.Problem1.NoFood
            | Notification.Problem1.NoInputProducts
            | Notification.Problem1.NoFishingGoods;

        private static int _startupFrames;
        private static bool _recoveryMode = true;

        public static bool RecoveryMode
        {
            get { return _recoveryMode; }
        }

        public static void ResetForLevel()
        {
            _startupFrames = 0;
            _recoveryMode = true;
        }

        public static void Update()
        {
            if (!_recoveryMode)
                return;

            if (_startupFrames < StartupPriorityFrames)
                _startupFrames++;
            if (_startupFrames >= StartupPriorityFrames)
                _recoveryMode = false;
        }

        public static bool IsPriorityMatch(
            ushort targetBuilding,
            TransferManager.TransferReason reason)
        {
            BuildingManager manager = BuildingManager.instance;
            int buildingLimit = manager == null
                ? 0
                : CityAirMobilityCapacity.GetUShortBufferLimit(
                    manager.m_buildings.m_size,
                    manager.m_buildings.m_buffer.Length);
            if (manager == null
                || targetBuilding == 0
                || targetBuilding >= buildingLimit)
            {
                return false;
            }

            ref Building building =
                ref manager.m_buildings.m_buffer[targetBuilding];
            if ((building.m_flags & Building.Flags.Created) == 0)
                return false;

            Notification.Problem1 problems =
                building.m_problems.m_Problems1 & SupportedShortages;
            return IsCompatibleShortage(reason, problems);
        }

        public static void MarkPriorityDispatchSelected()
        {
            _recoveryMode = false;
        }

        private static bool IsCompatibleShortage(
            TransferManager.TransferReason reason,
            Notification.Problem1 problems)
        {
            Notification.Problem1 accepted;
            switch (reason)
            {
                case TransferManager.TransferReason.Goods:
                case TransferManager.TransferReason.LuxuryProducts:
                    accepted = Notification.Problem1.NoGoods
                               | Notification.Problem1.NoInputProducts;
                    break;
                case TransferManager.TransferReason.Coal:
                case TransferManager.TransferReason.Petrol:
                    accepted = Notification.Problem1.NoFuel
                               | Notification.Problem1.NoResources
                               | Notification.Problem1.NoInputProducts;
                    break;
                case TransferManager.TransferReason.Food:
                    accepted = Notification.Problem1.NoFood
                               | Notification.Problem1.NoInputProducts;
                    break;
                case TransferManager.TransferReason.Fish:
                    accepted = Notification.Problem1.NoFishingGoods
                               | Notification.Problem1.NoInputProducts;
                    break;
                case TransferManager.TransferReason.Oil:
                case TransferManager.TransferReason.Ore:
                case TransferManager.TransferReason.Logs:
                case TransferManager.TransferReason.Grain:
                    accepted = Notification.Problem1.NoResources
                               | Notification.Problem1.NoInputProducts;
                    break;
                case TransferManager.TransferReason.AnimalProducts:
                case TransferManager.TransferReason.Flours:
                case TransferManager.TransferReason.Paper:
                case TransferManager.TransferReason.PlanedTimber:
                case TransferManager.TransferReason.Petroleum:
                case TransferManager.TransferReason.Plastics:
                case TransferManager.TransferReason.Glass:
                case TransferManager.TransferReason.Metals:
                    accepted = Notification.Problem1.NoInputProducts;
                    break;
                default:
                    return false;
            }
            return (problems & accepted) != Notification.Problem1.None;
        }
    }

    internal static class CargoDroneDispatchContext
    {
        private sealed class LandingZoneCandidateCache
        {
            public uint BuildIndex;
            public Vector3 NativeAccess;
            public Vector3 BuildingPosition;
            public float BuildingAngle;
            public int BuildingPrefabIndex;
            public Vector3[] Primary = new Vector3[0];
            public Vector3[] Secondary = new Vector3[0];
        }

        private const float MinimumFlightDistance = 1f;
        private const int DroneSelectionsBeforeRoadDispatch = 4;
        private const uint DiagnosticsIntervalMask = 2047u;
        private static readonly float[] ClearanceDistances =
        {
            4f, 8f, 12f, 16f, 24f, 32f, 48f, 64f, 80f, 96f
        };
        private const float LandingZoneBaySpacing = 12f;
        private const float LandingZoneMarginOffset = 9f;
        private const float MaximumRoadMarginSupportDrop = 2.5f;
        private const float MinimumLandingZoneFrontage = 96f;
        private const float MaximumLandingZoneFrontage = 192f;
        private const float LandingZonePerimeterRoadInset = 6f;
        private static readonly float[] TargetRoadOffsets =
        {
            0f,
            8f, -8f,
            16f, -16f,
            24f, -24f,
            32f, -32f,
            48f, -48f,
            64f, -64f,
            80f, -80f,
            96f, -96f
        };
        private static readonly float[] PassengerLandingRoadOffsets =
        {
            6f, -6f,
            12f, -12f,
            18f, -18f
        };
        private static readonly float[] PassengerLandingLaneQueries =
        {
            0f, 4f, -4f, 8f, -8f
        };
        private static readonly float[] PassengerLandingMarginOffsets =
        {
            5f, -5f, 8f, -8f, 0f
        };
        [ThreadStatic]
        private static CargoDroneDispatchIntent _current;

        private static int _transferScopes;
        private static int _eligibleScopes;
        private static int _cargoCreationChecks;
        private static int _selected;
        private static int _roadDispatchesReserved;
        private static int _consecutiveDroneSelections;
        private static int _disabled;
        private static int _invalidMatch;
        private static int _outsideConnection;
        private static int _payload;
        private static int _localPark;
        private static int _recoveryMode;
        private static int _fleetCap;
        private static int _offerDistance;
        private static int _noEligibleContext;
        private static int _consumedContext;
        private static int _reasonMismatch;
        private static int _prefabUnavailable;
        private static int _buildingUnavailable;
        private static int _sourceLaunch;
        private static int _targetEndpoint;
        private static int _exactDistance;
        private static int _targetColumn;
        private static int _nativeFlightRuntimeUnavailable;
        private static int _releasedTargetAxisFallback;
        private static int _roadMarginTargetFallback;
        private static int _targetCandidateColumnReject;
        private static int _targetCandidateGroundReject;
        private static int _targetCandidateReservationReject;
        private static int _priorityScopes;
        private static int _normalScopes;
        private static bool _diagnosticsReported;
        private static readonly Dictionary<long, LandingZoneCandidateCache>
            LandingZoneCandidates =
                new Dictionary<long, LandingZoneCandidateCache>();

        public static void ResetForLevel()
        {
            _current = default(CargoDroneDispatchIntent);
            CargoDronePriorityService.ResetForLevel();
            LandingZoneCandidates.Clear();
            ResetWindow();
            _consecutiveDroneSelections = 0;
            _diagnosticsReported = false;
        }

        public static CargoDroneDispatchScope Begin(
            TransferManager.TransferReason reason,
            TransferManager.TransferOffer offerOut,
            TransferManager.TransferOffer offerIn,
            int payload)
        {
            CargoDroneDispatchScope scope = new CargoDroneDispatchScope
            {
                Previous = _current
            };
            _current = default(CargoDroneDispatchIntent);
            Increment(ref _transferScopes);

            ushort sourceBuilding = offerOut.Building;
            ushort targetBuilding = offerIn.Building;
            if (!CityAirMobilitySettings.AllowCargoDrones)
            {
                Increment(ref _disabled);
                return scope;
            }
            if ((byte)reason == byte.MaxValue
                || sourceBuilding == 0
                || targetBuilding == 0
                || sourceBuilding == targetBuilding)
            {
                Increment(ref _invalidMatch);
                return scope;
            }
            if (IsOutsideConnection(sourceBuilding)
                || IsOutsideConnection(targetBuilding))
            {
                Increment(ref _outsideConnection);
                return scope;
            }
            if (payload < 1)
            {
                Increment(ref _payload);
                return scope;
            }
            if (offerOut.m_isLocalPark != 0
                && offerOut.m_isLocalPark == offerIn.m_isLocalPark)
            {
                Increment(ref _localPark);
                return scope;
            }
            bool priorityDelivery =
                CargoDronePriorityService.IsPriorityMatch(
                    targetBuilding,
                    reason);
            if (CargoDronePriorityService.RecoveryMode
                && !priorityDelivery)
            {
                Increment(ref _recoveryMode);
                return scope;
            }
            if (CargoDroneController.CountDedicatedVehicles()
                >= CityAirMobilitySettings.MaximumCargoDrones)
            {
                Increment(ref _fleetCap);
                return scope;
            }

            float offerDistance = Vector3.Distance(
                offerOut.Position,
                offerIn.Position);
            if (offerDistance < MinimumFlightDistance)
            {
                Increment(ref _offerDistance);
                return scope;
            }

            _current = new CargoDroneDispatchIntent
            {
                Eligible = true,
                Consumed = false,
                Reason = reason,
                SourceBuilding = sourceBuilding,
                TargetBuilding = targetBuilding,
                Payload = payload,
                PriorityDelivery = priorityDelivery
            };
            if (priorityDelivery)
                Increment(ref _priorityScopes);
            else
                Increment(ref _normalScopes);
            Increment(ref _eligibleScopes);
            return scope;
        }

        public static void End(CargoDroneDispatchScope scope)
        {
            // Both the postfix and finalizer close the same invocation. A
            // second restore could revive a parent match already consumed by
            // another postfix between these two callbacks.
            if (scope == null || scope.Closed)
                return;
            scope.Closed = true;
            _current = scope.Previous;
        }

        public static bool TryAuthorizeCreation(
            TransferManager.TransferReason reason,
            Vector3 spawnPosition,
            VehicleInfo droneInfo,
            out ushort sourceBuilding,
            out ushort targetBuilding,
            out int payload,
            out Vector3 launchPosition,
            out Vector3 destination)
        {
            sourceBuilding = 0;
            targetBuilding = 0;
            payload = 0;
            launchPosition = spawnPosition;
            destination = Vector3.zero;
            Increment(ref _cargoCreationChecks);

            CargoDroneDispatchIntent intent = _current;
            if (!intent.Eligible)
            {
                Increment(ref _noEligibleContext);
                return false;
            }
            if (intent.Consumed)
            {
                Increment(ref _consumedContext);
                return false;
            }
            if (intent.Reason != reason)
            {
                Increment(ref _reasonMismatch);
                return false;
            }
            if (droneInfo == null)
            {
                Increment(ref _prefabUnavailable);
                return false;
            }

            BuildingManager buildings = BuildingManager.instance;
            int buildingLimit = buildings == null
                ? 0
                : CityAirMobilityCapacity.GetUShortBufferLimit(
                    buildings.m_buildings.m_size,
                    buildings.m_buildings.m_buffer.Length);
            if (buildings == null
                || intent.SourceBuilding >= buildingLimit
                || intent.TargetBuilding >= buildingLimit)
            {
                Increment(ref _buildingUnavailable);
                return false;
            }

            ref Building source =
                ref buildings.m_buildings.m_buffer[intent.SourceBuilding];
            ref Building target =
                ref buildings.m_buildings.m_buffer[intent.TargetBuilding];
            BuildingAI sourceAi = source.Info == null
                ? null
                : source.Info.m_buildingAI;
            BuildingAI targetAi = target.Info == null
                ? null
                : target.Info.m_buildingAI;
            if ((source.m_flags & Building.Flags.Created) == 0
                || (target.m_flags & Building.Flags.Created) == 0
                || sourceAi == null
                || targetAi == null
                || sourceAi is OutsideConnectionAI
                || targetAi is OutsideConnectionAI)
            {
                Increment(ref _buildingUnavailable);
                return false;
            }

            if (!TryResolveLaunchPosition(
                    intent.SourceBuilding,
                    intent.TargetBuilding,
                    (byte)intent.Reason,
                    droneInfo,
                    out launchPosition))
            {
                Increment(ref _sourceLaunch);
                return false;
            }

            Vector3 targetDirection;
            Randomizer targetRandomizer = CreateEndpointRandomizer(
                intent.SourceBuilding,
                intent.TargetBuilding,
                (byte)intent.Reason,
                true);
            targetAi.CalculateUnspawnPosition(
                intent.TargetBuilding,
                ref target,
                ref targetRandomizer,
                droneInfo,
                out destination,
                out targetDirection);

            if (destination == Vector3.zero)
            {
                Increment(ref _targetEndpoint);
                return false;
            }
            Vector3 finalTouchdown;
            if (!TryResolveClearTargetPosition(
                    destination,
                    targetDirection,
                    intent.TargetBuilding,
                    droneInfo,
                    0,
                    out finalTouchdown)
                || finalTouchdown == Vector3.zero)
            {
                Increment(ref _targetColumn);
                return false;
            }

            // The native access point is only an input to the bounded
            // touchdown resolver. Once that resolver accepts a concrete
            // surface position, every flight-geometry gate must use that
            // same reserved point; validating a corridor to the raw access
            // and then steering to the resolved touchdown can leave the
            // unvalidated final approach crossing the target building.
            float exactDistance = Vector3.Distance(
                launchPosition,
                finalTouchdown);
            if (exactDistance < MinimumFlightDistance)
            {
                Increment(ref _exactDistance);
                return false;
            }
            float altitudeOffset;
            if (!CargoDroneController.TryResolveFlightAltitude(
                    0,
                    launchPosition,
                    finalTouchdown,
                    out altitudeOffset))
            {
                Increment(ref _nativeFlightRuntimeUnavailable);
                return false;
            }

            // A successful drone proof must not monopolize ordinary local
            // freight. Consume every fifth otherwise-drone-capable creation
            // as an unchanged vanilla road dispatch. This preserves one
            // matched cargo transaction and lets the source building's
            // original CargoTruckAI create, load, route and release its van or
            // lorry without duplicating or fabricating material.
            if (_consecutiveDroneSelections
                >= DroneSelectionsBeforeRoadDispatch)
            {
                intent.Consumed = true;
                _current = intent;
                _consecutiveDroneSelections = 0;
                Increment(ref _roadDispatchesReserved);
                return false;
            }

            intent.Consumed = true;
            _current = intent;
            if (intent.PriorityDelivery)
                CargoDronePriorityService.MarkPriorityDispatchSelected();
            sourceBuilding = intent.SourceBuilding;
            targetBuilding = intent.TargetBuilding;
            payload = intent.Payload;
            Increment(ref _selected);
            if (_consecutiveDroneSelections < int.MaxValue)
                _consecutiveDroneSelections++;
            return true;
        }

        public static void EmitDiagnosticsIfDue()
        {
            SimulationManager simulation = SimulationManager.instance;
            if (simulation == null
                || (_transferScopes == 0 && _cargoCreationChecks == 0)
                || (_diagnosticsReported
                    && (simulation.m_currentFrameIndex
                        & DiagnosticsIntervalMask) != 0u))
            {
                return;
            }

            // Keep the already-maintained gate evidence intact so the player
            // can request it through the session snapshot without enabling
            // periodic advanced diagnostics.
            if (!CityAirMobilitySettings.AdvancedDiagnostics)
                return;

            _diagnosticsReported = true;
            CityAirMobilityDiagnostics.Advanced("[CityAirMobility] Cargo-drone dispatch gates"
                      + " transfers=" + _transferScopes
                      + " eligibleScopes=" + _eligibleScopes
                      + " cargoCreateChecks=" + _cargoCreationChecks
                      + " selected=" + _selected
                      + " roadDispatchesReserved="
                      + _roadDispatchesReserved
                      + " rejectedDisabled=" + _disabled
                      + " rejectedInvalidMatch=" + _invalidMatch
                      + " rejectedOutsideConnection=" + _outsideConnection
                      + " rejectedPayload=" + _payload
                      + " rejectedLocalPark=" + _localPark
                      + " rejectedRecoveryMode=" + _recoveryMode
                      + " rejectedFleetCap=" + _fleetCap
                      + " rejectedOfferDistance=" + _offerDistance
                      + " rejectedNoEligibleContext=" + _noEligibleContext
                      + " rejectedConsumedContext=" + _consumedContext
                      + " rejectedReasonMismatch=" + _reasonMismatch
                      + " rejectedPrefabUnavailable=" + _prefabUnavailable
                      + " rejectedBuildingUnavailable=" + _buildingUnavailable
                      + " rejectedSourceLaunch=" + _sourceLaunch
                      + " rejectedTargetEndpoint=" + _targetEndpoint
                      + " rejectedExactDistance=" + _exactDistance
                      + " rejectedTargetLandingSearch=" + _targetColumn
                      + " rejectedNativeFlightRuntime="
                      + _nativeFlightRuntimeUnavailable
                      + " releasedV1TargetAxisFallback="
                      + _releasedTargetAxisFallback
                      + " roadMarginTargetFallback="
                      + _roadMarginTargetFallback
                      + " targetCandidateColumnReject="
                      + _targetCandidateColumnReject
                      + " targetCandidateGroundReject="
                      + _targetCandidateGroundReject
                      + " targetCandidateReservationReject="
                      + _targetCandidateReservationReject
                      + " priorityScopes=" + _priorityScopes
                      + " normalScopes=" + _normalScopes
                      + " dispatchMode="
                      + (CargoDronePriorityService.RecoveryMode
                          ? "shortage-first"
                          : "normal")
                      + " payloadCapacity="
                      + CargoDronePrefab.CargoCapacity + ".");
            ResetWindow();
        }

        public static CargoDroneDispatchSnapshot CaptureDiagnosticsSnapshot()
        {
            CargoDroneDispatchSnapshot snapshot =
                new CargoDroneDispatchSnapshot
                {
                    Allowed = CityAirMobilitySettings.AllowCargoDrones,
                    RecoveryMode = CargoDronePriorityService.RecoveryMode,
                    MaximumDrones =
                        CityAirMobilitySettings.MaximumCargoDrones,
                    TransferScopes = _transferScopes,
                    EligibleScopes = _eligibleScopes,
                    CargoCreationChecks = _cargoCreationChecks,
                    Selected = _selected,
                    RoadDispatchesReserved = _roadDispatchesReserved,
                    RejectedDisabled = _disabled,
                    RejectedInvalidMatch = _invalidMatch,
                    RejectedOutsideConnection = _outsideConnection,
                    RejectedPayload = _payload,
                    RejectedLocalPark = _localPark,
                    RejectedRecoveryMode = _recoveryMode,
                    RejectedFleetCap = _fleetCap,
                    RejectedOfferDistance = _offerDistance,
                    RejectedNoEligibleContext = _noEligibleContext,
                    RejectedConsumedContext = _consumedContext,
                    RejectedReasonMismatch = _reasonMismatch,
                    RejectedPrefabUnavailable = _prefabUnavailable,
                    RejectedBuildingUnavailable = _buildingUnavailable,
                    RejectedSourceLaunch = _sourceLaunch,
                    RejectedTargetEndpoint = _targetEndpoint,
                    RejectedExactDistance = _exactDistance,
                    RejectedTargetLandingSearch = _targetColumn,
                    RejectedNativeFlightRuntime =
                        _nativeFlightRuntimeUnavailable,
                    TargetCandidateColumnReject =
                        _targetCandidateColumnReject,
                    TargetCandidateGroundReject =
                        _targetCandidateGroundReject,
                    TargetCandidateReservationReject =
                        _targetCandidateReservationReject
                };

            VehicleManager manager = VehicleManager.instance;
            if (manager == null)
                return snapshot;

            int limit = CityAirMobilityCapacity.GetUShortBufferLimit(
                manager.m_vehicles.m_size,
                manager.m_vehicles.m_buffer.Length);
            snapshot.VehicleRecordLimit = Math.Max(0, limit - 1);
            for (int vehicleIndex = 1;
                 vehicleIndex < limit;
                 vehicleIndex++)
            {
                ref Vehicle data =
                    ref manager.m_vehicles.m_buffer[vehicleIndex];
                if ((data.m_flags & Vehicle.Flags.Created) == 0)
                    continue;

                snapshot.CreatedVehicles++;
                if (CargoDronePrefab.IsDedicated(data.Info))
                    snapshot.DedicatedVehicles++;
            }
            return snapshot;
        }

        private static void Increment(ref int counter)
        {
            if (counter < int.MaxValue)
                counter++;
        }

        private static void ResetWindow()
        {
            _transferScopes = 0;
            _eligibleScopes = 0;
            _cargoCreationChecks = 0;
            _selected = 0;
            _roadDispatchesReserved = 0;
            _disabled = 0;
            _invalidMatch = 0;
            _outsideConnection = 0;
            _payload = 0;
            _localPark = 0;
            _recoveryMode = 0;
            _fleetCap = 0;
            _offerDistance = 0;
            _noEligibleContext = 0;
            _consumedContext = 0;
            _reasonMismatch = 0;
            _prefabUnavailable = 0;
            _buildingUnavailable = 0;
            _sourceLaunch = 0;
            _targetEndpoint = 0;
            _exactDistance = 0;
            _targetColumn = 0;
            _nativeFlightRuntimeUnavailable = 0;
            _releasedTargetAxisFallback = 0;
            _roadMarginTargetFallback = 0;
            _targetCandidateColumnReject = 0;
            _targetCandidateGroundReject = 0;
            _targetCandidateReservationReject = 0;
            _priorityScopes = 0;
            _normalScopes = 0;
        }

        private static bool IsOutsideConnection(ushort buildingId)
        {
            BuildingManager manager = BuildingManager.instance;
            int buildingLimit = manager == null
                ? 0
                : CityAirMobilityCapacity.GetUShortBufferLimit(
                    manager.m_buildings.m_size,
                    manager.m_buildings.m_buffer.Length);
            if (buildingId == 0 || buildingId >= buildingLimit)
                return false;

            ref Building building =
                ref manager.m_buildings.m_buffer[buildingId];
            return building.Info != null
                   && building.Info.m_buildingAI is OutsideConnectionAI;
        }

        internal static bool TryResolveLaunchPosition(
            ushort sourceBuilding,
            ushort targetBuilding,
            byte transferType,
            VehicleInfo droneInfo,
            out Vector3 launchPosition)
        {
            launchPosition = Vector3.zero;
            BuildingManager buildings = BuildingManager.instance;
            int buildingLimit = buildings == null
                ? 0
                : CityAirMobilityCapacity.GetUShortBufferLimit(
                    buildings.m_buildings.m_size,
                    buildings.m_buildings.m_buffer.Length);
            if (buildings == null
                || sourceBuilding == 0
                || sourceBuilding >= buildingLimit)
            {
                return false;
            }

            ref Building source =
                ref buildings.m_buildings.m_buffer[sourceBuilding];
            BuildingAI sourceAi = source.Info == null
                ? null
                : source.Info.m_buildingAI;
            if ((source.m_flags & Building.Flags.Created) == 0
                || sourceAi == null
                || droneInfo == null)
            {
                return false;
            }

            Randomizer sourceRandomizer = CreateEndpointRandomizer(
                sourceBuilding,
                targetBuilding,
                transferType,
                false);
            Vector3 sourceAccess;
            Vector3 sourceDirection;
            sourceAi.CalculateUnspawnPosition(
                sourceBuilding,
                ref source,
                ref sourceRandomizer,
                droneInfo,
                out sourceAccess,
                out sourceDirection);

            if (sourceAccess != Vector3.zero
                && TryUseClearLaunchEndpoint(
                    sourceAccess,
                    sourceAccess.y,
                    TerrainManager.instance,
                    out launchPosition))
            {
                return true;
            }

            Vector3 origin = sourceAccess == Vector3.zero
                ? source.m_position
                : sourceAccess;
            Vector3 outward = origin - source.m_position;
            outward.y = 0f;
            if (outward.sqrMagnitude < 0.01f)
                outward = Vector3.forward;
            outward.Normalize();
            Vector3 lateral = new Vector3(-outward.z, 0f, outward.x);

            for (int i = 0; i < ClearanceDistances.Length; i++)
            {
                if (TryUseDirectionalEndpoints(
                        origin,
                        outward,
                        lateral,
                        ClearanceDistances[i],
                        origin.y,
                        TerrainManager.instance,
                        out launchPosition))
                {
                    return true;
                }
            }
            return false;
        }

        internal static Randomizer CreateEndpointRandomizer(
            ushort sourceBuilding,
            ushort targetBuilding,
            byte transferType,
            bool targetEndpoint)
        {
            uint seed = ((uint)sourceBuilding << 16)
                        ^ targetBuilding
                        ^ ((uint)transferType << 8)
                        ^ (targetEndpoint ? 0x6D2B79F5u : 0x1B873593u);
            return new Randomizer((int)seed);
        }

        internal static bool TryResolveClearTargetPosition(
            Vector3 nativeAccess,
            Vector3 facingPoint,
            ushort targetBuilding,
            VehicleInfo vehicleInfo,
            ushort landingVehicleId,
            out Vector3 landingPosition)
        {
            landingPosition = Vector3.zero;
            Vector3 entryPosition;
            if (TryUseClearEndpoint(
                    nativeAccess,
                    nativeAccess.y,
                    TerrainManager.instance,
                    out entryPosition)
                && CargoDroneController.IsGroundTouchdownClear(
                    landingVehicleId,
                    entryPosition)
                && !FlyingCarFlightRegistry.IsLandingReserved(
                    entryPosition,
                    landingVehicleId))
            {
                landingPosition = entryPosition;
                return true;
            }

            Vector3 currentAxis = facingPoint - nativeAccess;
            if (TryResolveClearTargetPositionAlongAxis(
                    nativeAccess,
                    currentAxis,
                    landingVehicleId,
                    out landingPosition))
            {
                return true;
            }

            // Released v1.0.0-v1.1.1 treated the second native result as an
            // offset axis directly. Some building AIs publish values for
            // which that released interpretation is the only bounded clear
            // target. Retain it only as a cargo-only fallback behind every
            // current endpoint safety gate.
            Vector3 releasedV1Axis = facingPoint;
            if (releasedV1Axis.sqrMagnitude >= 0.01f
                && Vector3.Cross(currentAxis, releasedV1Axis).sqrMagnitude
                   >= 0.0001f
                && TryResolveClearTargetPositionAlongAxis(
                    nativeAccess,
                    releasedV1Axis,
                    landingVehicleId,
                    out landingPosition))
            {
                Increment(ref _releasedTargetAxisFallback);
                return true;
            }

            if (!TryResolveClearCargoRoadMarginTargetPosition(
                    nativeAccess,
                    targetBuilding,
                    vehicleInfo,
                    landingVehicleId,
                    out landingPosition))
            {
                return false;
            }

            Increment(ref _roadMarginTargetFallback);
            return true;
        }

        private static bool TryResolveClearTargetPositionAlongAxis(
            Vector3 nativeAccess,
            Vector3 axis,
            ushort landingVehicleId,
            out Vector3 landingPosition)
        {
            landingPosition = Vector3.zero;
            axis.y = 0f;
            if (axis.sqrMagnitude < 0.01f)
                return false;
            axis.Normalize();

            TerrainManager terrain = TerrainManager.instance;
            for (int i = 0; i < TargetRoadOffsets.Length; i++)
            {
                Vector3 candidate =
                    nativeAccess + axis * TargetRoadOffsets[i];
                Vector3 clearPosition;
                if (!TryUseClearEndpoint(
                        candidate,
                        nativeAccess.y,
                        terrain,
                        out clearPosition))
                {
                    Increment(ref _targetCandidateColumnReject);
                    continue;
                }
                if (!CargoDroneController.IsGroundTouchdownClear(
                        landingVehicleId,
                        clearPosition))
                {
                    Increment(ref _targetCandidateGroundReject);
                    continue;
                }
                if (FlyingCarFlightRegistry.IsLandingReserved(clearPosition))
                {
                    Increment(ref _targetCandidateReservationReject);
                    continue;
                }

                landingPosition = clearPosition;
                return true;
            }
            return false;
        }

        private static bool TryResolveClearCargoRoadMarginTargetPosition(
            Vector3 nativeAccess,
            ushort targetBuilding,
            VehicleInfo vehicleInfo,
            ushort landingVehicleId,
            out Vector3 landingPosition)
        {
            landingPosition = Vector3.zero;
            BuildingManager buildings = BuildingManager.instance;
            int buildingLimit = buildings == null
                ? 0
                : CityAirMobilityCapacity.GetUShortBufferLimit(
                    buildings.m_buildings.m_size,
                    buildings.m_buildings.m_buffer.Length);
            if (vehicleInfo == null
                || targetBuilding == 0
                || targetBuilding >= buildingLimit)
            {
                return false;
            }

            Vector3 firstLanePosition;
            Vector3 firstLaneDirection;
            if (!TryResolveCompatibleRoadLanePosition(
                    nativeAccess,
                    vehicleInfo,
                    NetInfo.LaneType.Vehicle,
                    32f,
                    false,
                    false,
                    out firstLanePosition,
                    out firstLaneDirection))
            {
                return false;
            }
            firstLaneDirection.y = 0f;
            if (firstLaneDirection.sqrMagnitude < 0.01f)
                return false;
            firstLaneDirection.Normalize();

            Vector3 buildingPosition =
                buildings.m_buildings.m_buffer[targetBuilding].m_position;
            TerrainManager terrain = TerrainManager.instance;
            for (int i = 0; i < TargetRoadOffsets.Length; i++)
            {
                Vector3 query = nativeAccess
                                + firstLaneDirection
                                * TargetRoadOffsets[i];
                Vector3 lanePosition;
                Vector3 laneDirection;
                if (!TryResolveCompatibleRoadLanePosition(
                        query,
                        vehicleInfo,
                        NetInfo.LaneType.Vehicle,
                        32f,
                        false,
                        false,
                        out lanePosition,
                        out laneDirection))
                {
                    continue;
                }
                laneDirection.y = 0f;
                if (laneDirection.sqrMagnitude < 0.01f)
                    continue;
                laneDirection.Normalize();

                Vector3 lateral = new Vector3(
                    -laneDirection.z,
                    0f,
                    laneDirection.x);
                Vector3 sideReference = nativeAccess - lanePosition;
                sideReference.y = 0f;
                if (sideReference.sqrMagnitude < 0.25f)
                {
                    sideReference = buildingPosition - lanePosition;
                    sideReference.y = 0f;
                }
                if (Vector3.Dot(sideReference, lateral) < 0f)
                    lateral = -lateral;

                Vector3 clearPosition;
                if (!TryUseSupportedRoadMargin(
                        lanePosition + lateral * 5f,
                        lanePosition.y,
                        terrain,
                        out clearPosition))
                {
                    Increment(ref _targetCandidateColumnReject);
                    continue;
                }
                if (!CargoDroneController.IsGroundTouchdownClear(
                        landingVehicleId,
                        clearPosition))
                {
                    Increment(ref _targetCandidateGroundReject);
                    continue;
                }
                if (FlyingCarFlightRegistry.IsLandingReserved(
                        clearPosition,
                        landingVehicleId))
                {
                    Increment(ref _targetCandidateReservationReject);
                    continue;
                }

                landingPosition = clearPosition;
                return true;
            }
            return false;
        }

        internal static bool TryResolveClearRoadMarginTargetPosition(
            Vector3 nativeAccess,
            ushort targetBuilding,
            ushort landingVehicleId,
            ref Vehicle vehicleData,
            out Vector3 landingPosition)
        {
            return TryResolveClearRoadMarginTargetPosition(
                nativeAccess,
                targetBuilding,
                landingVehicleId,
                ref vehicleData,
                true,
                false,
                Vector3.zero,
                out landingPosition);
        }

        internal static bool TryResolveClearRoadMarginTargetPosition(
            Vector3 nativeAccess,
            ushort targetBuilding,
            ushort landingVehicleId,
            ref Vehicle vehicleData,
            bool requireImmediateGroundClearance,
            out Vector3 landingPosition)
        {
            return TryResolveClearRoadMarginTargetPosition(
                nativeAccess,
                targetBuilding,
                landingVehicleId,
                ref vehicleData,
                requireImmediateGroundClearance,
                false,
                Vector3.zero,
                out landingPosition);
        }

        internal static bool TryRetainOrResolveRoadMarginTargetPosition(
            Vector3 nativeAccess,
            ushort targetBuilding,
            ushort landingVehicleId,
            ref Vehicle vehicleData,
            Vector3 preferredLandingPosition,
            out Vector3 landingPosition)
        {
            return TryResolveClearRoadMarginTargetPosition(
                nativeAccess,
                targetBuilding,
                landingVehicleId,
                ref vehicleData,
                false,
                true,
                preferredLandingPosition,
                out landingPosition);
        }

        private static bool TryResolveClearRoadMarginTargetPosition(
            Vector3 nativeAccess,
            ushort targetBuilding,
            ushort landingVehicleId,
            ref Vehicle vehicleData,
            bool requireImmediateGroundClearance,
            bool hasPreferredLandingPosition,
            Vector3 preferredLandingPosition,
            out Vector3 landingPosition)
        {
            landingPosition = Vector3.zero;
            BuildingManager buildings = BuildingManager.instance;
            int buildingLimit = buildings == null
                ? 0
                : CityAirMobilityCapacity.GetUShortBufferLimit(
                    buildings.m_buildings.m_size,
                    buildings.m_buildings.m_buffer.Length);
            if (targetBuilding == 0 || targetBuilding >= buildingLimit)
                return false;

            ref Building target =
                ref buildings.m_buildings.m_buffer[targetBuilding];
            if (hasPreferredLandingPosition
                && TryRetainStoredOffCarriagewayBay(
                    preferredLandingPosition,
                    target.m_position,
                    landingVehicleId,
                    ref vehicleData,
                    out landingPosition))
            {
                return true;
            }

            LandingZoneCandidateCache candidates;
            if (!TryGetLandingZoneCandidates(
                    nativeAccess,
                    targetBuilding,
                    ref vehicleData,
                    out candidates))
            {
                return false;
            }

            if (hasPreferredLandingPosition
                && TryRetainPreferredLandingZoneCandidate(
                    candidates.Primary,
                    preferredLandingPosition,
                    landingVehicleId,
                    out landingPosition))
            {
                return true;
            }
            if (hasPreferredLandingPosition
                && TryRetainPreferredLandingZoneCandidate(
                    candidates.Secondary,
                    preferredLandingPosition,
                    landingVehicleId,
                    out landingPosition))
            {
                return true;
            }

            return TrySelectLandingZoneCandidate(
                       candidates.Primary,
                       landingVehicleId,
                       requireImmediateGroundClearance,
                       out landingPosition)
                   || TrySelectLandingZoneCandidate(
                       candidates.Secondary,
                       landingVehicleId,
                       requireImmediateGroundClearance,
                       out landingPosition);
        }

        private static bool TryRetainStoredOffCarriagewayBay(
            Vector3 preferred,
            Vector3 buildingPosition,
            ushort landingVehicleId,
            ref Vehicle vehicleData,
            out Vector3 landingPosition)
        {
            landingPosition = Vector3.zero;
            Vector3 lanePosition;
            Vector3 laneDirection;
            if (!TryResolveCompatibleRoadLanePosition(
                    preferred,
                    ref vehicleData,
                    out lanePosition,
                    out laneDirection))
            {
                return false;
            }
            laneDirection.y = 0f;
            if (laneDirection.sqrMagnitude < 0.01f)
                return false;
            laneDirection.Normalize();
            Vector3 lateral =
                new Vector3(-laneDirection.z, 0f, laneDirection.x);
            Vector3 sideReference = buildingPosition - lanePosition;
            sideReference.y = 0f;
            if (Vector3.Dot(sideReference, lateral) < 0f)
                lateral = -lateral;
            Vector3 expected;
            if (!TryUseSupportedRoadMargin(
                    lanePosition + lateral * LandingZoneMarginOffset,
                    lanePosition.y,
                    TerrainManager.instance,
                    out expected))
            {
                return false;
            }
            Vector3 delta = expected - preferred;
            delta.y = 0f;
            if (delta.sqrMagnitude >= 1f
                || FlyingCarFlightRegistry.IsLandingReserved(
                    preferred,
                    landingVehicleId))
            {
                return false;
            }
            landingPosition = preferred;
            return true;
        }

        private static bool TryGetLandingZoneCandidates(
            Vector3 nativeAccess,
            ushort targetBuilding,
            ref Vehicle vehicleData,
            out LandingZoneCandidateCache candidates)
        {
            candidates = null;
            BuildingManager buildings = BuildingManager.instance;
            SimulationManager simulation = SimulationManager.instance;
            if (buildings == null
                || simulation == null
                || targetBuilding == 0
                || vehicleData.Info == null)
            {
                return false;
            }

            ref Building target =
                ref buildings.m_buildings.m_buffer[targetBuilding];
            int buildingPrefabIndex = target.Info == null
                ? -1
                : target.Info.m_prefabDataIndex;
            int compatibility = vehicleData.Info.m_prefabDataIndex;
            if (vehicleData.Info.m_vehicleAI is AmbulanceAI)
                compatibility ^= 1 << 20;
            if ((vehicleData.m_flags2 & Vehicle.Flags2.EventRoadPass) != 0)
                compatibility ^= 1 << 21;
            long cacheKey = ((long)(uint)compatibility << 32)
                            ^ targetBuilding;
            if (LandingZoneCandidates.TryGetValue(cacheKey, out candidates)
                && candidates.BuildIndex == simulation.m_currentBuildIndex
                && candidates.BuildingPrefabIndex == buildingPrefabIndex
                && Mathf.Abs(candidates.BuildingAngle - target.m_angle)
                   < 0.0001f
                && (candidates.BuildingPosition - target.m_position)
                   .sqrMagnitude < 0.01f
                && (candidates.NativeAccess - nativeAccess)
                   .sqrMagnitude < 1f)
            {
                return true;
            }

            Vector3 firstLanePosition;
            Vector3 firstLaneDirection;
            if (!TryResolveCompatibleRoadLanePosition(
                    nativeAccess,
                    ref vehicleData,
                    out firstLanePosition,
                    out firstLaneDirection))
            {
                return false;
            }
            firstLaneDirection.y = 0f;
            if (firstLaneDirection.sqrMagnitude < 0.01f)
                return false;
            firstLaneDirection.Normalize();

            BuildingInfo buildingInfo = target.Info;
            float halfWidth = buildingInfo == null
                ? 16f
                : Mathf.Max(4f, buildingInfo.m_cellWidth * 4f);
            float halfLength = buildingInfo == null
                ? 16f
                : Mathf.Max(4f, buildingInfo.m_cellLength * 4f);
            float frontage = Mathf.Clamp(
                Mathf.Ceil(
                    Mathf.Max(
                        MinimumLandingZoneFrontage,
                        (halfWidth + halfLength) * 2f)
                    / LandingZoneBaySpacing)
                * LandingZoneBaySpacing,
                MinimumLandingZoneFrontage,
                MaximumLandingZoneFrontage);
            List<Vector3> primary = new List<Vector3>();
            List<Vector3> secondary = new List<Vector3>();
            TerrainManager terrain = TerrainManager.instance;
            for (float offset = -frontage;
                 offset <= frontage + 0.01f;
                 offset += LandingZoneBaySpacing)
            {
                AddLandingZoneRoadCandidate(
                    primary,
                    nativeAccess + firstLaneDirection * offset,
                    target.m_position,
                    ref vehicleData,
                    terrain);
            }

            float angle = target.m_angle;
            Vector3 buildingForward =
                new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle));
            Vector3 buildingRight =
                new Vector3(buildingForward.z, 0f, -buildingForward.x);
            float perimeterHalfWidth =
                halfWidth + LandingZonePerimeterRoadInset;
            float perimeterHalfLength =
                halfLength + LandingZonePerimeterRoadInset;
            for (float along = -halfWidth;
                 along <= halfWidth + 0.01f;
                 along += LandingZoneBaySpacing)
            {
                AddLandingZoneRoadCandidate(
                    secondary,
                    target.m_position + buildingRight * along
                    + buildingForward * perimeterHalfLength,
                    target.m_position,
                    ref vehicleData,
                    terrain);
                AddLandingZoneRoadCandidate(
                    secondary,
                    target.m_position + buildingRight * along
                    - buildingForward * perimeterHalfLength,
                    target.m_position,
                    ref vehicleData,
                    terrain);
            }
            for (float along = -halfLength;
                 along <= halfLength + 0.01f;
                 along += LandingZoneBaySpacing)
            {
                AddLandingZoneRoadCandidate(
                    secondary,
                    target.m_position + buildingForward * along
                    + buildingRight * perimeterHalfWidth,
                    target.m_position,
                    ref vehicleData,
                    terrain);
                AddLandingZoneRoadCandidate(
                    secondary,
                    target.m_position + buildingForward * along
                    - buildingRight * perimeterHalfWidth,
                    target.m_position,
                    ref vehicleData,
                    terrain);
            }

            SortLandingZoneCandidates(primary, nativeAccess);
            SortLandingZoneCandidates(secondary, nativeAccess);
            candidates = new LandingZoneCandidateCache
            {
                BuildIndex = simulation.m_currentBuildIndex,
                NativeAccess = nativeAccess,
                BuildingPosition = target.m_position,
                BuildingAngle = target.m_angle,
                BuildingPrefabIndex = buildingPrefabIndex,
                Primary = primary.ToArray(),
                Secondary = secondary.ToArray()
            };
            LandingZoneCandidates[cacheKey] = candidates;
            return true;
        }

        private static void AddLandingZoneRoadCandidate(
            List<Vector3> candidates,
            Vector3 query,
            Vector3 buildingPosition,
            ref Vehicle vehicleData,
            TerrainManager terrain)
        {
            Vector3 lanePosition;
            Vector3 laneDirection;
            if (!TryResolveCompatibleRoadLanePosition(
                    query,
                    ref vehicleData,
                    out lanePosition,
                    out laneDirection))
            {
                return;
            }
            laneDirection.y = 0f;
            if (laneDirection.sqrMagnitude < 0.01f)
                return;
            laneDirection.Normalize();

            Vector3 lateral =
                new Vector3(-laneDirection.z, 0f, laneDirection.x);
            Vector3 sideReference = buildingPosition - lanePosition;
            sideReference.y = 0f;
            if (Vector3.Dot(sideReference, lateral) < 0f)
                lateral = -lateral;

            Vector3 clearPosition;
            Vector3 margin =
                lanePosition + lateral * LandingZoneMarginOffset;
            if (!TryUseSupportedRoadMargin(
                    margin,
                    lanePosition.y,
                    terrain,
                    out clearPosition))
            {
                return;
            }

            for (int index = 0; index < candidates.Count; index++)
            {
                Vector3 delta = candidates[index] - clearPosition;
                delta.y = 0f;
                if (delta.sqrMagnitude < 1f)
                    return;
            }
            candidates.Add(clearPosition);

            // A live traffic lane is deliberately not a landing bay. If no
            // off-carriageway margin exists, this journey remains native road
            // traffic instead of taking off toward a terminal that congestion
            // can occupy throughout the flight.
        }

        private static void SortLandingZoneCandidates(
            List<Vector3> candidates,
            Vector3 nativeAccess)
        {
            candidates.Sort(delegate(Vector3 left, Vector3 right)
            {
                Vector3 leftDelta = left - nativeAccess;
                Vector3 rightDelta = right - nativeAccess;
                leftDelta.y = 0f;
                rightDelta.y = 0f;
                return leftDelta.sqrMagnitude.CompareTo(
                    rightDelta.sqrMagnitude);
            });
        }

        private static bool TryRetainPreferredLandingZoneCandidate(
            Vector3[] candidates,
            Vector3 preferred,
            ushort landingVehicleId,
            out Vector3 landingPosition)
        {
            landingPosition = Vector3.zero;
            for (int index = 0; index < candidates.Length; index++)
            {
                Vector3 delta = candidates[index] - preferred;
                delta.y = 0f;
                if (delta.sqrMagnitude >= 1f
                    || FlyingCarFlightRegistry.IsLandingReserved(
                        preferred,
                        landingVehicleId))
                {
                    continue;
                }
                landingPosition = preferred;
                return true;
            }
            return false;
        }

        private static bool TrySelectLandingZoneCandidate(
            Vector3[] candidates,
            ushort landingVehicleId,
            bool requireImmediateGroundClearance,
            out Vector3 landingPosition)
        {
            landingPosition = Vector3.zero;
            for (int index = 0; index < candidates.Length; index++)
            {
                Vector3 candidate = candidates[index];
                if ((requireImmediateGroundClearance
                     && !AirborneFlightPrimitives.IsGroundPositionClear(
                         landingVehicleId,
                         candidate))
                    || FlyingCarFlightRegistry.IsLandingReserved(
                        candidate,
                        landingVehicleId))
                {
                    continue;
                }
                landingPosition = candidate;
                return true;
            }
            return false;
        }

        internal static bool TryResolveServiceLandingZoneTargetPosition(
            Vector3 nativeAccess,
            ushort targetBuilding,
            ushort landingVehicleId,
            ref Vehicle vehicleData,
            bool requireImmediateGroundClearance,
            out Vector3 landingPosition)
        {
            return TryResolveClearRoadMarginTargetPosition(
                nativeAccess,
                targetBuilding,
                landingVehicleId,
                ref vehicleData,
                requireImmediateGroundClearance,
                out landingPosition);
        }

        internal static bool TryResolveClearPassengerTrafficStep(
            Vector3 currentLandingPosition,
            ushort landingVehicleId,
            ref Vehicle vehicleData,
            out Vector3 landingPosition)
        {
            landingPosition = Vector3.zero;

            Vector3 lanePosition;
            Vector3 laneDirection;
            if (!TryResolveCompatibleRoadLanePosition(
                    currentLandingPosition,
                    ref vehicleData,
                    out lanePosition,
                    out laneDirection))
            {
                return false;
            }
            laneDirection.y = 0f;
            if (laneDirection.sqrMagnitude < 0.01f)
                return false;
            laneDirection.Normalize();
            Vector3 lateral =
                new Vector3(-laneDirection.z, 0f, laneDirection.x);

            TerrainManager terrain = TerrainManager.instance;
            for (int roadIndex = 0;
                 roadIndex < PassengerLandingRoadOffsets.Length;
                 roadIndex++)
            {
                Vector3 roadQuery = currentLandingPosition
                                    + laneDirection
                                    * PassengerLandingRoadOffsets[roadIndex];
                for (int laneIndex = 0;
                     laneIndex < PassengerLandingLaneQueries.Length;
                     laneIndex++)
                {
                    Vector3 laneQuery = roadQuery
                                        + lateral
                                        * PassengerLandingLaneQueries[laneIndex];
                    Vector3 candidateLanePosition;
                    Vector3 candidateLaneDirection;
                    if (!TryResolveCompatibleRoadLanePosition(
                            laneQuery,
                            ref vehicleData,
                            out candidateLanePosition,
                            out candidateLaneDirection))
                    {
                        continue;
                    }
                    candidateLaneDirection.y = 0f;
                    if (candidateLaneDirection.sqrMagnitude < 0.01f)
                        continue;
                    candidateLaneDirection.Normalize();
                    Vector3 candidateLateral = new Vector3(
                        -candidateLaneDirection.z,
                        0f,
                        candidateLaneDirection.x);

                    for (int marginIndex = 0;
                         marginIndex < PassengerLandingMarginOffsets.Length;
                         marginIndex++)
                    {
                        Vector3 candidate = candidateLanePosition
                                            + candidateLateral
                                            * PassengerLandingMarginOffsets[
                                                marginIndex];
                        float deltaX =
                            candidate.x - currentLandingPosition.x;
                        float deltaZ =
                            candidate.z - currentLandingPosition.z;
                        if (deltaX * deltaX + deltaZ * deltaZ < 16f)
                            continue;

                        if (TryUseClearPassengerTrafficStep(
                                candidate,
                                terrain,
                                landingVehicleId,
                                ref vehicleData,
                                out landingPosition))
                        {
                            return true;
                        }
                    }
                }
            }
            return false;
        }

        private static bool TryUseClearPassengerTrafficStep(
            Vector3 candidate,
            TerrainManager terrain,
            ushort landingVehicleId,
            ref Vehicle vehicleData,
            out Vector3 landingPosition)
        {
            landingPosition = Vector3.zero;
            Vector3 candidateLanePosition;
            Vector3 ignoredLaneDirection;
            if (!TryResolveCompatibleRoadLanePosition(
                    candidate,
                    ref vehicleData,
                    out candidateLanePosition,
                    out ignoredLaneDirection))
            {
                return false;
            }
            Vector3 clearPosition;
            if (!TryUseSupportedRoadMargin(
                    candidate,
                    candidateLanePosition.y,
                    terrain,
                    out clearPosition)
                || !UniversalFlyingCarController
                    .IsPassengerTrafficStepPositionClear(
                    landingVehicleId,
                    clearPosition)
                || FlyingCarFlightRegistry.IsLandingReserved(
                    clearPosition,
                    landingVehicleId))
            {
                return false;
            }

            landingPosition = clearPosition;
            return true;
        }

        private static bool TryResolveCompatibleRoadLanePosition(
            Vector3 candidate,
            ref Vehicle vehicleData,
            out Vector3 lanePosition,
            out Vector3 laneDirection)
        {
            lanePosition = Vector3.zero;
            laneDirection = Vector3.zero;
            VehicleInfo info = vehicleData.Info;
            NetManager netManager = NetManager.instance;
            if (info == null || netManager == null)
                return false;

            bool ambulance = info.m_vehicleAI is AmbulanceAI;
            NetInfo.LaneType laneTypes = NetInfo.LaneType.Vehicle;
            if (ambulance)
                laneTypes |= NetInfo.LaneType.TransportVehicle;
            float maximumLaneDistance = ambulance ? 32f : 12f;
            bool allowUnderground =
                ambulance
                && (vehicleData.m_flags
                    & (Vehicle.Flags.Importing
                       | Vehicle.Flags.Exporting)) != 0;
            bool ignoreClosed =
                ambulance
                && (vehicleData.m_flags2
                    & Vehicle.Flags2.EventRoadPass) != 0;

            return TryResolveCompatibleRoadLanePosition(
                candidate,
                info,
                laneTypes,
                maximumLaneDistance,
                allowUnderground,
                ignoreClosed,
                out lanePosition,
                out laneDirection);
        }

        internal static bool TryResolveRoadHandoffPosition(
            Vector3 landingPosition,
            ref Vehicle vehicleData,
            out Vector3 lanePosition)
        {
            Vector3 ignoredDirection;
            return TryResolveCompatibleRoadLanePosition(
                landingPosition,
                ref vehicleData,
                out lanePosition,
                out ignoredDirection);
        }

        private static bool TryResolveCompatibleRoadLanePosition(
            Vector3 candidate,
            VehicleInfo info,
            NetInfo.LaneType laneTypes,
            float maximumLaneDistance,
            bool allowUnderground,
            bool ignoreClosed,
            out Vector3 lanePosition,
            out Vector3 laneDirection)
        {
            lanePosition = Vector3.zero;
            laneDirection = Vector3.zero;
            NetManager netManager = NetManager.instance;
            if (info == null || netManager == null)
                return false;

            PathUnit.Position positionA;
            PathUnit.Position positionB;
            float distanceA;
            float distanceB;
            if (!PathManager.FindPathPosition(
                    candidate,
                    ItemClass.Service.Road,
                    laneTypes,
                    info.m_vehicleType,
                    info.vehicleCategory,
                    allowUnderground,
                    false,
                    maximumLaneDistance,
                    false,
                    false,
                    ignoreClosed,
                    out positionA,
                    out positionB,
                    out distanceA,
                    out distanceB))
            {
                return false;
            }

            PathUnit.Position selected =
                positionB.m_segment != 0
                && (positionA.m_segment == 0 || distanceB < distanceA)
                    ? positionB
                    : positionA;
            if (selected.m_segment == 0)
                return false;

            uint laneId = PathManager.GetLaneID(selected);
            if (laneId == 0u
                || laneId >= (uint)netManager.m_lanes.m_buffer.Length)
            {
                return false;
            }
            netManager.m_lanes.m_buffer[laneId]
                .CalculatePositionAndDirection(
                    selected.m_offset * (1f / 255f),
                    out lanePosition,
                    out laneDirection);
            if (float.IsNaN(lanePosition.x)
                || float.IsInfinity(lanePosition.x)
                || float.IsNaN(lanePosition.y)
                || float.IsInfinity(lanePosition.y)
                || float.IsNaN(lanePosition.z)
                || float.IsInfinity(lanePosition.z))
            {
                return false;
            }
            return laneDirection.sqrMagnitude > 0.001f;
        }

        private static bool TryUseDirectionalEndpoints(
            Vector3 origin,
            Vector3 forward,
            Vector3 lateral,
            float distance,
            float minimumHeight,
            TerrainManager terrain,
            out Vector3 clearPosition)
        {
            Vector3 diagonalA = (forward + lateral).normalized;
            Vector3 diagonalB = (forward - lateral).normalized;
            return TryUseClearLaunchEndpoint(
                       origin + forward * distance,
                       minimumHeight,
                       terrain,
                       out clearPosition)
                   || TryUseClearLaunchEndpoint(
                       origin + lateral * distance,
                       minimumHeight,
                       terrain,
                       out clearPosition)
                   || TryUseClearLaunchEndpoint(
                       origin - lateral * distance,
                       minimumHeight,
                       terrain,
                       out clearPosition)
                   || TryUseClearLaunchEndpoint(
                       origin - forward * distance,
                       minimumHeight,
                       terrain,
                       out clearPosition)
                   || TryUseClearLaunchEndpoint(
                       origin + diagonalA * distance,
                       minimumHeight,
                       terrain,
                       out clearPosition)
                   || TryUseClearLaunchEndpoint(
                       origin + diagonalB * distance,
                       minimumHeight,
                       terrain,
                       out clearPosition)
                   || TryUseClearLaunchEndpoint(
                       origin - diagonalB * distance,
                       minimumHeight,
                       terrain,
                       out clearPosition)
                   || TryUseClearLaunchEndpoint(
                       origin - diagonalA * distance,
                       minimumHeight,
                       terrain,
                       out clearPosition);
        }

        private static bool TryUseClearLaunchEndpoint(
            Vector3 candidate,
            float minimumHeight,
            TerrainManager terrain,
            out Vector3 clearPosition)
        {
            if (!TryUseClearEndpoint(
                    candidate,
                    minimumHeight,
                    terrain,
                    out clearPosition))
            {
                return false;
            }

            if (!CargoDroneController.IsGroundTouchdownClear(
                    0,
                    clearPosition)
                || FlyingCarFlightRegistry.IsLandingReserved(clearPosition))
            {
                clearPosition = Vector3.zero;
                return false;
            }
            return true;
        }

        private static bool TryUseClearEndpoint(
            Vector3 candidate,
            out Vector3 clearPosition)
        {
            return TryUseClearEndpoint(
                candidate,
                candidate.y,
                TerrainManager.instance,
                out clearPosition);
        }

        private static bool TryUseClearEndpoint(
            Vector3 candidate,
            float minimumHeight,
            TerrainManager terrain,
            out Vector3 clearPosition)
        {
            clearPosition = Vector3.zero;
            if (terrain != null)
            {
                candidate.y = Mathf.Max(
                    minimumHeight,
                    terrain.SampleDetailHeight(candidate));
            }
            if (!FlyingCarCollisionAvoidance.IsVerticalColumnClear(candidate))
                return false;

            clearPosition = candidate;
            return true;
        }

        private static bool TryUseSupportedRoadMargin(
            Vector3 candidate,
            float roadHeight,
            TerrainManager terrain,
            out Vector3 clearPosition)
        {
            clearPosition = Vector3.zero;
            if (terrain == null)
                return false;

            float surfaceHeight = terrain.SampleDetailHeight(candidate);
            if (Mathf.Abs(roadHeight - surfaceHeight)
                > MaximumRoadMarginSupportDrop)
            {
                return false;
            }

            return TryUseClearEndpoint(
                candidate,
                roadHeight,
                terrain,
                out clearPosition);
        }

        internal static bool IsTerrainSupportedRoadMargin(Vector3 position)
        {
            TerrainManager terrain = TerrainManager.instance;
            return terrain != null
                   && Mathf.Abs(
                       position.y - terrain.SampleDetailHeight(position))
                   <= MaximumRoadMarginSupportDrop;
        }
    }

    internal static class CargoDronePrefab
    {
        internal const int SmallCargoCapacity = 1000;
        internal const int MediumCargoCapacity = 3000;
        internal const int CargoCapacity = 6000;
        internal const int NativeCargoCapacity = 8000;
        internal const int MaximumAcceptedNativeLoad = ushort.MaxValue;
        internal const float SmallPhysicalScale = 0.60f;
        internal const float MediumPhysicalScale = 0.80f;
        internal const float LargePhysicalScale = 1.00f;
        private const string PrefabName = "Cargo Drone";
        private const string PrefabDescription =
            "A flying cargo vehicle delivering supplies between buildings.";
        private static readonly Vector3 SelectionProxySize =
            new Vector3(3f, 1.25f, 3f);
        private static VehicleInfo _smallInfo;
        private static VehicleInfo _mediumInfo;
        private static VehicleInfo _largeInfo;
        private static readonly GameObject[] Roots = new GameObject[3];
        private static readonly VehicleInfoGen[] SelectionGeneratedInfos =
            new VehicleInfoGen[3];
        private static Locale _registeredLocale;
        private static bool _initializationAttempted;
        private static bool _selectionConfirmed;
        private static int _nextBalancedTier;
        private static uint _tierCountFrame = uint.MaxValue;
        private static int _cachedSmallCount;
        private static int _cachedMediumCount;
        private static int _cachedLargeCount;

        public static void ResetForLevel()
        {
            _tierCountFrame = uint.MaxValue;
            _cachedSmallCount = 0;
            _cachedMediumCount = 0;
            _cachedLargeCount = 0;
        }

        public static bool Initialize()
        {
            ApplyLocalization();
            if (AreAllTiersRegistered())
                return true;
            if (_initializationAttempted)
                return false;

            _initializationAttempted = true;
            VehicleInfo source = FindSourceCargoPrefab();
            if (source == null)
            {
                Debug.LogError("[CityAirMobility] Dedicated cargo-drone prefab"
                               + " initialization failed: no loaded CargoTruckAI"
                               + " source geometry was available.");
                return false;
            }

            bool registrationStarted = false;
            try
            {
                _largeInfo = CreateTierPrefab(
                    source,
                    PrefabName,
                    NativeCargoCapacity,
                    2);
                _smallInfo = CreateTierPrefab(
                    source,
                    "Small Cargo Drone",
                    NativeCargoCapacity,
                    0);
                _mediumInfo = CreateTierPrefab(
                    source,
                    "Medium Cargo Drone",
                    NativeCargoCapacity,
                    1);

                registrationStarted = true;
                PrefabCollection<VehicleInfo>.InitializePrefabs(
                    "CityAirMobilityCargoDrone",
                    new[] { _largeInfo, _smallInfo, _mediumInfo },
                    null);
                PrefabCollection<VehicleInfo>.BindPrefabs();
                if (!AreAllTiersRegistered())
                    throw new InvalidOperationException(
                        "One or more cargo-drone tiers did not receive a valid"
                        + " unique prefab index.");

                ApplyLocalization();
                Debug.Log("[CityAirMobility] Dedicated Cargo Drone prefabs registered"
                          + " smallIndex=" + _smallInfo.m_prefabDataIndex
                          + " mediumIndex=" + _mediumInfo.m_prefabDataIndex
                          + " largeIndex=" + _largeInfo.m_prefabDataIndex
                          + " sourceGeometry=" + source.name
                          + " balancedVisualTiers=small/medium/large"
                          + " nativeCargoCapacity="
                          + NativeCargoCapacity
                          + " selectionProxy="
                          + SelectionProxySize.x.ToString("0.##")
                          + "x" + SelectionProxySize.y.ToString("0.##")
                          + "x" + SelectionProxySize.z.ToString("0.##")
                          + " ai=CargoDroneAI.");
                return true;
            }
            catch (Exception exception)
            {
                Debug.LogError("[CityAirMobility] Dedicated cargo-drone prefab"
                               + " initialization failed: " + exception);
                if (!registrationStarted)
                {
                    _smallInfo = null;
                    _mediumInfo = null;
                    _largeInfo = null;
                    for (int i = 0;
                         i < SelectionGeneratedInfos.Length;
                         i++)
                    {
                        if (SelectionGeneratedInfos[i] != null)
                        {
                            UnityEngine.Object.DestroyImmediate(
                                SelectionGeneratedInfos[i]);
                        }
                        SelectionGeneratedInfos[i] = null;
                        if (Roots[i] != null)
                            UnityEngine.Object.DestroyImmediate(Roots[i]);
                        Roots[i] = null;
                    }
                }
                else
                {
                    Debug.LogError(
                        "[CityAirMobility] Cargo-drone prefab registration"
                        + " had already begun; registered objects are retained"
                        + " to avoid dangling PrefabCollection references."
                        + " CAM will remain inactive until the game restarts.");
                }
                return false;
            }
        }

        public static void RefreshLocalization()
        {
            ApplyLocalization();
        }

        private static void ApplyLocalization()
        {
            try
            {
                LocaleManager manager = LocaleManager.instance;
                if (manager == null)
                    return;

                FieldInfo localeField = typeof(LocaleManager).GetField(
                    "m_Locale",
                    BindingFlags.Instance
                    | BindingFlags.Public
                    | BindingFlags.NonPublic);
                Locale locale = localeField == null
                    ? null
                    : localeField.GetValue(manager) as Locale;
                if (locale == null || ReferenceEquals(locale, _registeredLocale))
                    return;

                AddLocalizedVehicleText(locale, PrefabName);
                AddLocalizedVehicleText(locale, "Small Cargo Drone");
                AddLocalizedVehicleText(locale, "Medium Cargo Drone");
                AddLocalizedVehicleText(locale, "Large Cargo Drone");
                _registeredLocale = locale;
            }
            catch (Exception exception)
            {
                Debug.LogWarning(
                    "[CityAirMobility] Cargo Drone UI text registration failed: "
                    + exception.Message);
            }
        }

        private static void AddLocalizedVehicleText(
            Locale locale,
            string prefabName)
        {
            AddLocalizedText(locale, "VEHICLE_TITLE", prefabName, prefabName);
            AddLocalizedText(
                locale,
                "VEHICLE_DESC",
                prefabName,
                PrefabDescription);
            AddLocalizedText(
                locale,
                "VEHICLE_SHORT_DESC",
                prefabName,
                PrefabDescription);
        }

        private static void AddLocalizedText(
            Locale locale,
            string identifier,
            string key,
            string value)
        {
            try
            {
                locale.AddLocalizedString(
                    new Locale.Key
                    {
                        m_Identifier = identifier,
                        m_Key = key
                    },
                    value);
            }
            catch (ArgumentException)
            {
                // Locale entries can survive a level reload; overwrite below.
            }

            Locale.SetOverriddenLocalizedStrings(
                identifier,
                key,
                new[] { value });
        }

        public static VehicleInfo SelectForCargoCreation(
            VehicleInfo requested,
            Vector3 spawnPosition,
            TransferManager.TransferReason reason)
        {
            if (!CityAirMobilitySettings.AllowCargoDrones
                || requested == null
                || requested.m_vehicleAI == null
                || requested.m_vehicleAI is CargoDroneAI
                || !(requested.m_vehicleAI is CargoTruckAI)
                || (byte)reason == byte.MaxValue
                || !AreAllTiersRegistered()
                || CargoDroneController.CountDedicatedVehicles()
                   >= CityAirMobilitySettings.MaximumCargoDrones)
            {
                return requested;
            }

            ushort sourceBuilding;
            ushort targetBuilding;
            int payload;
            Vector3 launchPosition;
            Vector3 destination;
            if (!CargoDroneDispatchContext.TryAuthorizeCreation(
                    reason,
                    spawnPosition,
                    _largeInfo,
                    out sourceBuilding,
                    out targetBuilding,
                    out payload,
                    out launchPosition,
                    out destination))
            {
                return requested;
            }

            int smallCount;
            int mediumCount;
            int largeCount;
            VehicleInfo selectedInfo = SelectBalancedTier(
                out smallCount,
                out mediumCount,
                out largeCount);
            CargoDroneController.RecordDedicatedCreationSelection();
            if (!_selectionConfirmed)
            {
                _selectionConfirmed = true;
                CityAirMobilityDiagnostics.Advanced("[CityAirMobility] Validated flight-only cargo dispatch selected"
                          + " dedicated Cargo Drone instead of road prefab="
                          + requested.name
                          + " transferReason=" + reason
                          + " sourceBuilding=" + sourceBuilding
                          + " targetBuilding=" + targetBuilding
                          + " matchedOffers=" + payload
                          + " selectedTier=" + selectedInfo.name
                          + " selectedCapacity="
                          + ((CargoTruckAI)selectedInfo.m_vehicleAI)
                              .m_cargoCapacity
                          + " liveTierCounts="
                          + smallCount + "/"
                          + mediumCount + "/"
                          + largeCount
                          + " allocation=balanced-thirds"
                          + " cap=" + CityAirMobilitySettings.MaximumCargoDrones + ".");
            }
            return selectedInfo;
        }

        public static bool IsDedicated(VehicleInfo info)
        {
            return info != null
                   && info.m_vehicleAI is CargoDroneAI;
        }

        public static float GetPhysicalScale(
            VehicleInfo info,
            ushort nativeLoad)
        {
            if (info == _smallInfo)
                return SmallPhysicalScale;
            if (info == _mediumInfo)
                return MediumPhysicalScale;
            if (info == _largeInfo)
                return LargePhysicalScale;
            if (nativeLoad <= SmallCargoCapacity)
                return SmallPhysicalScale;
            if (nativeLoad <= MediumCargoCapacity)
                return MediumPhysicalScale;
            return LargePhysicalScale;
        }

        public static string GetPhysicalSizeName(
            VehicleInfo info,
            ushort nativeLoad)
        {
            if (info == _smallInfo)
                return "small";
            if (info == _mediumInfo)
                return "medium";
            if (info == _largeInfo)
                return "large";
            if (nativeLoad <= SmallCargoCapacity)
                return "small";
            if (nativeLoad <= MediumCargoCapacity)
                return "medium";
            return "large";
        }

        public static string GetVehicleSummaryName(
            VehicleInfo info,
            ushort nativeLoad)
        {
            if (info == _smallInfo)
                return "Small drone";
            if (info == _mediumInfo)
                return "Medium drone";
            if (info == _largeInfo)
                return "Large drone";
            if (nativeLoad <= SmallCargoCapacity)
                return "Small drone";
            if (nativeLoad <= MediumCargoCapacity)
                return "Medium drone";
            return "Large drone";
        }

        public static int GetNominalSizeCapacity(
            VehicleInfo info,
            ushort nativeLoad)
        {
            if (info == _smallInfo)
                return SmallCargoCapacity;
            if (info == _mediumInfo)
                return MediumCargoCapacity;
            if (info == _largeInfo)
                return CargoCapacity;
            if (nativeLoad <= SmallCargoCapacity)
                return SmallCargoCapacity;
            if (nativeLoad <= MediumCargoCapacity)
                return MediumCargoCapacity;
            return CargoCapacity;
        }

        private static VehicleInfo SelectBalancedTier(
            out int smallCount,
            out int mediumCount,
            out int largeCount)
        {
            smallCount = 0;
            mediumCount = 0;
            largeCount = 0;
            VehicleManager manager = VehicleManager.instance;
            SimulationManager simulation = SimulationManager.instance;
            uint currentFrame = simulation == null
                ? uint.MaxValue
                : simulation.m_currentFrameIndex;
            int vehicleLimit = manager == null
                ? 0
                : CityAirMobilityCapacity.GetUShortBufferLimit(
                    manager.m_vehicles.m_size,
                    manager.m_vehicles.m_buffer.Length);
            if (manager != null && _tierCountFrame != currentFrame)
            {
                for (int vehicleIndex = 1;
                     vehicleIndex < vehicleLimit;
                     vehicleIndex++)
                {
                    ref Vehicle data =
                        ref manager.m_vehicles.m_buffer[vehicleIndex];
                    if ((data.m_flags & Vehicle.Flags.Created) == 0)
                        continue;

                    VehicleInfo info = data.Info;
                    if (info == _smallInfo)
                        smallCount++;
                    else if (info == _mediumInfo)
                        mediumCount++;
                    else if (info == _largeInfo)
                        largeCount++;
                }
                _tierCountFrame = currentFrame;
                _cachedSmallCount = smallCount;
                _cachedMediumCount = mediumCount;
                _cachedLargeCount = largeCount;
            }
            else if (manager != null)
            {
                smallCount = _cachedSmallCount;
                mediumCount = _cachedMediumCount;
                largeCount = _cachedLargeCount;
            }

            int minimum = Mathf.Min(
                smallCount,
                Mathf.Min(mediumCount, largeCount));
            for (int offset = 0; offset < 3; offset++)
            {
                int tier = (_nextBalancedTier + offset) % 3;
                int count = tier == 0
                    ? smallCount
                    : tier == 1
                        ? mediumCount
                        : largeCount;
                if (count != minimum)
                    continue;

                _nextBalancedTier = (tier + 1) % 3;
                if (tier == 0)
                    _cachedSmallCount++;
                else if (tier == 1)
                    _cachedMediumCount++;
                else
                    _cachedLargeCount++;
                return tier == 0
                    ? _smallInfo
                    : tier == 1
                        ? _mediumInfo
                        : _largeInfo;
            }

            _cachedLargeCount++;
            return _largeInfo;
        }

        private static VehicleInfo CreateTierPrefab(
            VehicleInfo source,
            string name,
            int cargoCapacity,
            int tierIndex)
        {
            VehicleInfo cloneInfo =
                UnityEngine.Object.Instantiate(source) as VehicleInfo;
            if (cloneInfo == null || cloneInfo.gameObject == null)
                throw new InvalidOperationException(
                    "Cargo source VehicleInfo could not be cloned for "
                    + name + ".");

            GameObject root = cloneInfo.gameObject;
            Roots[tierIndex] = root;
            root.name = name;
            root.hideFlags = HideFlags.HideAndDontSave;
            UnityEngine.Object.DontDestroyOnLoad(root);
            CargoTruckAI clonedCargoAi =
                cloneInfo.m_vehicleAI as CargoTruckAI;
            if (clonedCargoAi == null
                || clonedCargoAi.gameObject != root)
            {
                clonedCargoAi = root.GetComponent<CargoTruckAI>();
            }
            if (clonedCargoAi == null)
                throw new InvalidOperationException(
                    "Cloned cargo VehicleInfo did not retain a local"
                    + " CargoTruckAI source=" + source.name
                    + " tier=" + name
                    + " cloneComponents=" + DescribeComponents(root));

            CargoDroneAI droneAi = root.AddComponent<CargoDroneAI>();
            CopyInstanceFields(clonedCargoAi, droneAi);
            droneAi.m_cargoCapacity = cargoCapacity;
            droneAi.m_isHeavyVehicle = false;
            cloneInfo.name = name;
            cloneInfo.m_vehicleAI = droneAi;
            droneAi.m_info = cloneInfo;
            UnityEngine.Object.DestroyImmediate(clonedCargoAi);
            SelectionGeneratedInfos[tierIndex] =
                ConfigureSelectionProxy(cloneInfo, source, name);
            root.SetActive(false);
            return cloneInfo;
        }

        private static VehicleInfo FindSourceCargoPrefab()
        {
            VehicleInfo best = null;
            int bestScore = int.MinValue;
            float bestFootprint = float.MaxValue;
            int loaded = PrefabCollection<VehicleInfo>.LoadedCount();
            for (uint index = 0; index < loaded; index++)
            {
                VehicleInfo candidate =
                    PrefabCollection<VehicleInfo>.GetLoaded(index);
                CargoTruckAI cargoAi = candidate == null
                    ? null
                    : candidate.m_vehicleAI as CargoTruckAI;
                if (cargoAi == null
                    || cargoAi is CargoDroneAI
                    || candidate.m_class == null
                    || candidate.m_class.m_service
                       != ItemClass.Service.Industrial
                    || candidate.m_class.m_subService
                       != ItemClass.SubService.IndustrialGeneric
                    || (candidate.m_vehicleType
                        & VehicleInfo.VehicleType.Car) == 0)
                {
                    continue;
                }

                VehicleInfoGen generated = candidate.m_generatedInfo;
                float footprint = generated == null
                    ? float.MaxValue - 1f
                    : generated.m_size.x * generated.m_size.z;
                string candidateName = candidate.name ?? string.Empty;
                int score = 0;
                if (!cargoAi.m_isHeavyVehicle)
                    score += 100;
                if (string.Equals(
                        candidateName,
                        "Van",
                        StringComparison.OrdinalIgnoreCase))
                {
                    score += 1000;
                }
                else if (candidateName.IndexOf(
                             "van",
                             StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    score += 500;
                }

                if (best == null
                    || score > bestScore
                    || (score == bestScore && footprint < bestFootprint))
                {
                    best = candidate;
                    bestScore = score;
                    bestFootprint = footprint;
                }
            }
            return best;
        }

        private static void CopyInstanceFields(object source, object target)
        {
            // A source prefab may use a modded CargoTruckAI subclass. Its
            // private extension fields do not belong to our dedicated AI;
            // retain the inherited native cargo configuration only.
            Type type = typeof(CargoTruckAI);
            while (type != null && type != typeof(MonoBehaviour))
            {
                FieldInfo[] fields = type.GetFields(
                    BindingFlags.Instance
                    | BindingFlags.Public
                    | BindingFlags.NonPublic
                    | BindingFlags.DeclaredOnly);
                for (int i = 0; i < fields.Length; i++)
                {
                    FieldInfo field = fields[i];
                    if (field.IsStatic || field.IsInitOnly)
                        continue;
                    field.SetValue(target, field.GetValue(source));
                }
                type = type.BaseType;
            }
        }

        private static VehicleInfoGen ConfigureSelectionProxy(
            VehicleInfo cloneInfo,
            VehicleInfo source,
            string name)
        {
            VehicleInfoGen sourceGenerated = source == null
                ? null
                : source.m_generatedInfo;
            VehicleInfoGen generated = sourceGenerated == null
                ? ScriptableObject.CreateInstance<VehicleInfoGen>()
                : UnityEngine.Object.Instantiate(sourceGenerated)
                  as VehicleInfoGen;
            if (generated == null)
                throw new InvalidOperationException(
                    "Cargo-drone selection bounds could not be created.");

            generated.name = name + " Selection Bounds";
            generated.hideFlags = HideFlags.HideAndDontSave;
            generated.m_vehicleInfo = cloneInfo;
            generated.m_size = SelectionProxySize;
            generated.m_negativeHeight = 0f;
            cloneInfo.m_generatedInfo = generated;
            cloneInfo.m_lodMeshData =
                CreateSelectionMeshData(SelectionProxySize);
            return generated;
        }

        private static RenderGroup.MeshData CreateSelectionMeshData(
            Vector3 size)
        {
            float halfX = size.x * 0.5f;
            float halfZ = size.z * 0.5f;
            float top = size.y;
            Vector3[] vertices =
            {
                new Vector3(-halfX, 0f, -halfZ),
                new Vector3(halfX, 0f, -halfZ),
                new Vector3(halfX, top, -halfZ),
                new Vector3(-halfX, top, -halfZ),
                new Vector3(-halfX, 0f, halfZ),
                new Vector3(halfX, 0f, halfZ),
                new Vector3(halfX, top, halfZ),
                new Vector3(-halfX, top, halfZ)
            };
            int[] triangles =
            {
                0, 2, 1, 0, 3, 2,
                5, 7, 4, 5, 6, 7,
                4, 3, 0, 4, 7, 3,
                1, 6, 5, 1, 2, 6,
                3, 6, 2, 3, 7, 6,
                4, 1, 5, 4, 0, 1
            };
            RenderGroup.MeshData meshData =
                new RenderGroup.MeshData();
            meshData.m_vertices = vertices;
            meshData.m_triangles = triangles;
            meshData.m_bounds = new Bounds(
                new Vector3(0f, top * 0.5f, 0f),
                size);
            return meshData;
        }

        private static string DescribeComponents(GameObject root)
        {
            if (root == null)
                return "none";

            Component[] components = root.GetComponents<Component>();
            if (components == null || components.Length == 0)
                return "none";

            string description = string.Empty;
            for (int i = 0; i < components.Length; i++)
            {
                if (i != 0)
                    description += ",";
                Component component = components[i];
                description += component == null
                    ? "null"
                    : component.GetType().FullName;
            }
            return description;
        }

        private static bool IsRegistered(VehicleInfo info)
        {
            if (info == null || info.m_prefabDataIndex < 0)
                return false;
            try
            {
                return PrefabCollection<VehicleInfo>.GetPrefab(
                           (uint)info.m_prefabDataIndex)
                       == info;
            }
            catch
            {
                return false;
            }
        }

        private static bool AreAllTiersRegistered()
        {
            return IsRegistered(_smallInfo)
                   && IsRegistered(_mediumInfo)
                   && IsRegistered(_largeInfo);
        }
    }

    internal sealed class CargoDroneAI : CargoTruckAI
    {
        public override void GetBufferStatus(
            ushort vehicleID,
            ref Vehicle vehicleData,
            out string localeKey,
            out int current,
            out int max)
        {
            localeKey = "Default";
            current = vehicleData.m_transferSize;
            max = Mathf.Max(
                CargoDronePrefab.NativeCargoCapacity,
                current);
        }

        public override string GetVehicleName(
            ushort vehicleID,
            ref Vehicle vehicleData)
        {
            return CargoDronePrefab.GetVehicleSummaryName(
                vehicleData.Info,
                vehicleData.m_transferSize);
        }

        public override string GetLocalizedStatus(
            ushort vehicleID,
            ref Vehicle data,
            out InstanceID target)
        {
            if (data.m_targetBuilding == 0)
            {
                target = default(InstanceID);
                return "Awaiting instruction";
            }

            return base.GetLocalizedStatus(
                vehicleID,
                ref data,
                out target);
        }

        public override bool TrySpawn(
            ushort vehicleID,
            ref Vehicle data)
        {
            if (CargoDroneController.IsActive(vehicleID, ref data))
                return true;
            return CargoDroneController.TryStartBeforeRoadMovement(
                vehicleID,
                ref data);
        }

        public override void SimulationStep(
            ushort vehicleID,
            ref Vehicle data,
            Vector3 physicsLodRefPos)
        {
            if ((data.m_flags & Vehicle.Flags.WaitingCargo) != 0
                && data.m_waitCounter < 20)
            {
                data.m_waitCounter = 20;
            }

            if (!CargoDroneController.IsActive(vehicleID, ref data)
                && CargoDroneController.TryStartBeforeRoadMovement(
                    vehicleID,
                    ref data))
            {
                base.SimulationStep(vehicleID, ref data, physicsLodRefPos);
                return;
            }

            // The physical-frame override below prevents road movement.
            // Do not suppress the outer native lifecycle: CarAI must consume
            // ready/failed paths, invoke TrySpawn and perform its own cleanup
            // when this dedicated AI cannot accept a launch. Otherwise an
            // unspawned drone can retain WaitingPath forever on a ready path.
            Vehicle.Flags previousFlags = data.m_flags;
            uint previousPath = data.m_path;
            ushort previousSource = data.m_sourceBuilding;
            ushort previousTarget = data.m_targetBuilding;
            base.SimulationStep(vehicleID, ref data, physicsLodRefPos);
            if ((previousFlags & Vehicle.Flags.WaitingPath) != 0
                && (previousFlags & Vehicle.Flags.Spawned) == 0
                && (previousFlags != data.m_flags || previousPath != data.m_path))
            {
                CityAirMobilityDiagnostics.Advanced(
                    "[CityAirMobility] Native cargo launch boundary vehicle="
                    + vehicleID + " source=" + previousSource
                    + " target=" + previousTarget
                    + " flagsBefore=" + previousFlags
                    + " flagsAfter=" + data.m_flags
                    + " pathBefore=" + previousPath
                    + " pathAfter=" + data.m_path + ".");
            }
        }

        public override void SimulationStep(
            ushort vehicleID,
            ref Vehicle data,
            ref Vehicle.Frame frameData,
            ushort leaderID,
            ref Vehicle leaderData,
            int lodPhysics)
        {
            if (CargoDroneController.IsActive(vehicleID, ref data)
                || CargoDroneController.MustWaitForFlight(
                    vehicleID,
                    ref data))
            {
                return;
            }

            base.SimulationStep(
                vehicleID,
                ref data,
                ref frameData,
                leaderID,
                ref leaderData,
                lodPhysics);
        }
    }

    internal sealed class CargoDroneSummaryPresenter : MonoBehaviour
    {
        private CityServiceVehicleWorldInfoPanel _panel;
        private UITextField _nameField;
        private UILabel _typeLabel;
        private InstanceID _followedDrone;
        private VehicleInfo _followedPrefab;

        private static void ReleaseDroneCameraAtCurrentHeight(CameraController camera)
        {
            // Clearing an airborne target changes vanilla's height reference
            // to terrain. Rebase its ordinary zoom/pivot once, otherwise the
            // close follow zoom pulls the released camera down to road level.
            Vector3 worldPosition = camera.transform.position;
            Vector2 viewAngle = camera.m_currentAngle;
            Quaternion rotation = Quaternion.AngleAxis(viewAngle.x, Vector3.up)
                * Quaternion.AngleAxis(viewAngle.y, Vector3.right);
            Vector3 forward = rotation * Vector3.forward;
            Vector3 pivot = camera.m_currentPosition;
            float size = camera.m_currentSize;
            float terrainHeight = camera.m_currentHeight;
            TerrainManager terrain = TerrainManager.instance;
            if (terrain != null && camera.m_camera != null
                && camera.m_maxDistance > 0f && -forward.y > 0.01f)
            {
                float fieldScale = Mathf.Tan(
                    camera.m_camera.fieldOfView * Mathf.Deg2Rad);
                if (fieldScale > 0.001f)
                {
                    // Solve the native terrain-relative view at the current
                    // rendered world pose. Bounded refinement also handles
                    // terrain changes as the free-camera pivot moves ahead.
                    for (int iteration = 0; iteration < 16; iteration++)
                    {
                        terrainHeight = terrain.SampleRawHeightSmoothWithWater(
                            pivot, true, 2f);
                        float distanceScale = Mathf.Max(0f,
                            1f - terrainHeight / camera.m_maxDistance) / fieldScale;
                        float distance = size * distanceScale;
                        Vector3 rawCamera = worldPosition;
                        float offset = CameraController.CalculateCameraHeightOffset(
                            rawCamera, Mathf.Max(1f, distance));
                        float denominator = 0.05f - forward.y * distanceScale;
                        size = Mathf.Clamp(
                            (worldPosition.y - terrainHeight
                                - camera.m_minDistance * 0.25f - 2f * offset)
                                / denominator,
                            camera.m_minDistance, camera.m_maxDistance);
                        distance = size * distanceScale;
                        pivot = worldPosition + forward * distance;
                        pivot.y = terrainHeight + size * 0.05f
                            + camera.m_minDistance * 0.25f + offset;
                    }
                    camera.ClearTarget();
                    camera.m_targetPosition = camera.m_currentPosition = pivot;
                    camera.m_targetSize = camera.m_currentSize = size;
                    camera.m_targetHeight = camera.m_currentHeight = terrainHeight;
                    camera.m_currentAngle = viewAngle;
                    // UpdateCurrentPosition applies native zoom-dependent
                    // tilt to the target angle; invert it for this same view.
                    Vector2 targetAngle = viewAngle;
                    if (!camera.m_freeCamera && camera.m_maxTiltDistance > 0f)
                        targetAngle.y = 90f - (90f - viewAngle.y)
                            * (camera.m_maxTiltDistance * 0.5f + size)
                            / (camera.m_maxTiltDistance * 0.5f);
                    camera.m_targetAngle = targetAngle;
                    CityAirMobilityDiagnostics.Advanced(
                        "[CityAirMobility] Drone Follow camera released worldHeight="
                        + worldPosition.y + " freeCameraSize=" + size);
                    return;
                }
            }
            camera.ClearTarget();
        }

        private void UpdateFollowCancellation(InstanceID selected)
        {
            CameraController camera = ToolsModifierControl.cameraController;
            VehicleManager manager = VehicleManager.instance;
            if (camera == null || manager == null)
            {
                _followedDrone = InstanceID.Empty;
                _followedPrefab = null;
                return;
            }
            if (_followedDrone.Vehicle != 0)
            {
                ushort previous = _followedDrone.Vehicle;
                bool sameVehicle = previous < manager.m_vehicles.m_buffer.Length
                    && (manager.m_vehicles.m_buffer[previous].m_flags
                        & Vehicle.Flags.Created) != 0
                    && manager.m_vehicles.m_buffer[previous].Info == _followedPrefab;
                // Native selection and camera Follow are separate states.
                // Cancel only the drone target observed being followed,
                // never another camera target chosen by the player.
                if (sameVehicle && selected != _followedDrone
                    && camera.HasTarget(_followedDrone))
                {
                    ReleaseDroneCameraAtCurrentHeight(camera);
                    CityAirMobilityDiagnostics.Advanced(
                        "[CityAirMobility] Drone Follow cancelled after selection changed vehicle="
                        + previous + ".");
                }
                if (!sameVehicle || selected != _followedDrone
                    || !camera.HasTarget(_followedDrone))
                {
                    _followedDrone = InstanceID.Empty;
                    _followedPrefab = null;
                }
            }
            ushort current = selected.Vehicle;
            if (FlyingCarFlightRegistry.LevelActive && current != 0
                && current < manager.m_vehicles.m_buffer.Length)
            {
                ref Vehicle data = ref manager.m_vehicles.m_buffer[current];
                if ((data.m_flags & Vehicle.Flags.Created) != 0
                    && CargoDronePrefab.IsDedicated(data.Info)
                    && camera.HasTarget(selected))
                {
                    _followedDrone = selected;
                    _followedPrefab = data.Info;
                }
            }
        }

        private void LateUpdate()
        {
            FlyingCarVisuals.HideStaleCargoDrones();
            InstanceID selected = WorldInfoPanel.GetCurrentInstanceID();
            UpdateFollowCancellation(selected);
            if (selected.Vehicle == 0)
                return;

            VehicleManager manager = VehicleManager.instance;
            if (manager == null
                || selected.Vehicle >= manager.m_vehicles.m_buffer.Length)
            {
                return;
            }

            ref Vehicle selectedData =
                ref manager.m_vehicles.m_buffer[selected.Vehicle];
            ushort vehicleId =
                selectedData.GetFirstVehicle(selected.Vehicle);
            if (vehicleId == 0
                || vehicleId >= manager.m_vehicles.m_buffer.Length)
            {
                return;
            }

            ref Vehicle data = ref manager.m_vehicles.m_buffer[vehicleId];
            if ((data.m_flags & Vehicle.Flags.Created) == 0
                || !CargoDronePrefab.IsDedicated(data.Info))
            {
                return;
            }

            EnsurePanelFields();
            string label =
                CargoDronePrefab.GetVehicleSummaryName(
                    data.Info,
                    data.m_transferSize);
            int deliveryCount =
                CargoDroneController.GetCurrentFlightDeliveryCount(
                    ref data);
            string description =
                label
                + " | Current flight: "
                + deliveryCount
                + (deliveryCount == 1 ? " delivery" : " deliveries");
            if (CityAirMobilitySettings.AdvancedDiagnostics)
                description += " | Vehicle ID: " + vehicleId;
            if (_nameField != null && _nameField.text != label)
                _nameField.text = label;
            if (_typeLabel != null && _typeLabel.text != description)
                _typeLabel.text = description;
        }

        private void EnsurePanelFields()
        {
            if (_nameField != null && _typeLabel != null)
                return;

            _panel = UIView.library.Get<CityServiceVehicleWorldInfoPanel>(
                "CityServiceVehicleWorldInfoPanel");
            if (_panel == null)
                return;

            UIComponent panelComponent =
                _panel.GetComponent<UIComponent>();
            if (panelComponent == null)
                return;

            _nameField =
                panelComponent.Find<UITextField>("VehicleName");
            _typeLabel =
                panelComponent.Find<UILabel>("Type");
        }
    }
}
