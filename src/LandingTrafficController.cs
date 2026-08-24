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
                return true;

            FlyingCarFlightRegistry.EnsureLandingQueueArrival(
                vehicleId,
                ref data);
            bool ownsTurn = FlyingCarFlightRegistry.HasLandingQueuePriority(
                vehicleId,
                ref data);
            Quaternion clearLandingYaw = Quaternion.identity;
            bool surfaceClear = ownsTurn
                                && AirborneFlightPrimitives
                                    .TryResolveClearLandingYaw(
                                        vehicleId,
                                        ref data,
                                        landingPosition,
                                        out clearLandingYaw)
                                && AirborneFlightPrimitives
                                    .IsFinalDescentAreaClear(
                                        vehicleId,
                                        landingPosition);
            if (!surfaceClear)
            {
                FlyingCarFlightRegistry.SetLandingClearanceWait(
                    vehicleId,
                    ref data,
                    true);
                AirborneFlightPrimitives.HoldForLandingClearance(
                    vehicleId,
                    ref data);
                bool moved = flight.IsCargoDrone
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

            if (!FlyingCarFlightRegistry.HasStableLandingClearance(
                    vehicleId,
                    ref data))
            {
                AirborneFlightPrimitives.HoldForLandingClearance(
                    vehicleId,
                    ref data);
                return false;
            }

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
