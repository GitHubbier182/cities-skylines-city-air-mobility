using UnityEngine;

namespace CityAirMobility
{
    // Landing traffic control owns admission to an already selected terminal.
    // A persistently occupied terminal may be replaced only through the
    // category controller's bounded, validated alternative-landing contract.
    internal static class LandingTrafficController
    {
        public static bool MayAdvance(
            ushort vehicleId,
            ref Vehicle data,
            Vector3 landingPosition)
        {
            FlyingCarFlight flight;
            if (!FlyingCarFlightRegistry.TryGet(
                    vehicleId,
                    ref data,
                    out flight))
            {
                return false;
            }

            // Once admitted, descent is one uninterrupted transaction. The
            // stable-clearance observation and local FIFO exclusion are the
            // safety boundary; ATC cannot reverse a committed descent.
            if (flight.VerticalLandingCommitted)
            {
                FlyingCarFlightRegistry.RecordLandingWaitReason(vehicleId, "committed");
                return true;
            }

            FlyingCarFlightRegistry.EnsureLandingQueueArrival(
                vehicleId,
                ref data);
            bool ownsTurn = FlyingCarFlightRegistry.HasLandingQueuePriority(
                vehicleId,
                ref data);
            // Another arrival's turn is not evidence that our terminal is
            // occupied. Keep FIFO order and the relocation budget intact.
            if (!ownsTurn)
            {
                FlyingCarFlightRegistry.RecordLandingWaitReason(vehicleId, "fifo");
                FlyingCarFlightRegistry.SetLandingClearanceWait(
                    vehicleId,
                    ref data,
                    true);
                AirborneFlightPrimitives.HoldForLandingClearance(
                    vehicleId,
                    ref data);
                return false;
            }

            Quaternion clearLandingYaw = Quaternion.identity;
            bool surfaceClear = AirborneFlightPrimitives
                                    .TryResolveClearLandingYaw(
                                        vehicleId,
                                        ref data,
                                        landingPosition,
                                        out clearLandingYaw);
            if (!surfaceClear)
            {
                FlyingCarFlightRegistry.RecordLandingWaitReason(vehicleId, "surface-occupied");
                FlyingCarFlightRegistry.SetLandingClearanceWait(
                    vehicleId,
                    ref data,
                    true);
                AirborneFlightPrimitives.HoldForLandingClearance(
                    vehicleId,
                    ref data);
                bool moved = flight.IsCargoDrone
                             && !flight.CargoAbortAfterTouchdown
                    ? CargoDroneController.TryMoveLandingToRoadMargin(
                        vehicleId,
                        ref data)
                    : UniversalFlyingCarController
                        .TryMoveRoadLandingToAlternative(
                            vehicleId,
                            ref data,
                            landingPosition);
                if (!moved)
                {
                    FlyingCarFlightRegistry
                        .YieldBlockedLandingQueuePriority(
                            vehicleId,
                            ref data);
                }
                return false;
            }

            // A neighbouring committed descent is likewise temporary
            // serialization, not an occupied road margin to replace.
            if (!AirborneFlightPrimitives.IsFinalDescentAreaClear(
                    vehicleId,
                    landingPosition))
            {
                FlyingCarFlightRegistry.RecordLandingWaitReason(vehicleId, "neighbour-descent");
                FlyingCarFlightRegistry.SetLandingClearanceWait(
                    vehicleId,
                    ref data,
                    true);
                AirborneFlightPrimitives.HoldForLandingClearance(
                    vehicleId,
                    ref data);
                return false;
            }

            if (!FlyingCarFlightRegistry.HasStableLandingClearance(
                    vehicleId,
                    ref data))
            {
                FlyingCarFlightRegistry.RecordLandingWaitReason(vehicleId, "stable-clearance-window");
                AirborneFlightPrimitives.HoldForLandingClearance(
                    vehicleId,
                    ref data);
                return false;
            }

            FlyingCarFlightRegistry.RecordLandingWaitReason(vehicleId, "admitted");
            AirborneFlightPrimitives.ApplyLandingYawAtColumn(
                ref data,
                landingPosition,
                clearLandingYaw);
            FlyingCarFlightRegistry.SetLandingClearanceWait(
                vehicleId,
                ref data,
                false);
            return true;
        }
    }
}
