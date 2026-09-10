using UnityEngine;

namespace CityAirMobility
{
    // Stateless/immutable flight primitives shared by independent lifecycle
    // controllers. This surface owns no vehicle category, journey token,
    // assignment, transaction, retry, handback or release decision.
    internal static class AirborneFlightPrimitives
    {
        public static VehicleInfo GetFlightProfile(
            VehicleInfo source,
            Vehicle.Flags flags)
        {
            return UniversalFlyingCarController.GetFlightProfile(
                source,
                flags);
        }

        public static VehicleInfo GetTakeoffProfile(VehicleInfo source)
        {
            return UniversalFlyingCarController.GetTakeoffProfile(source);
        }

        public static float GetPlannedRoadJourneyDistance(
            ref Vehicle data,
            float directDistance)
        {
            return UniversalFlyingCarController
                .GetPlannedRoadJourneyDistance(
                    ref data,
                    directDistance);
        }

        public static bool IsLandingPositionClear(
            ushort vehicleId,
            Vector3 position)
        {
            return UniversalFlyingCarController.IsLandingPositionClear(
                vehicleId,
                position);
        }

        public static bool TryResolveClearLandingYaw(
            ushort vehicleId,
            ref Vehicle data,
            Vector3 position,
            out Quaternion rotation)
        {
            return UniversalFlyingCarController.TryResolveClearLandingYaw(
                vehicleId,
                ref data,
                position,
                out rotation);
        }

        public static void ApplyLandingYawAtColumn(
            ref Vehicle data,
            Vector3 position,
            Quaternion rotation)
        {
            UniversalFlyingCarController.ApplyLandingYawAtColumn(
                ref data,
                position,
                rotation);
        }

        public static bool IsGroundPositionClear(
            ushort vehicleId,
            Vector3 position)
        {
            return UniversalFlyingCarController.IsGroundPositionClear(
                vehicleId,
                position);
        }

        public static bool IsFinalDescentAreaClear(
            ushort vehicleId,
            Vector3 position)
        {
            return UniversalFlyingCarController.IsFinalDescentAreaClear(
                vehicleId,
                position);
        }

        public static void HoldForLandingClearance(
            ushort vehicleId,
            ref Vehicle data)
        {
            FlyingCarFlightRegistry.RunLandingClearanceHoldStep(
                vehicleId,
                ref data);
        }

        public static void HoldAtCurrentAirbornePose(ref Vehicle data)
        {
            UniversalFlyingCarController.HoldAtCurrentAirbornePose(
                ref data);
        }

        public static void StabilizeGroundedFrame(ref Vehicle data)
        {
            UniversalFlyingCarController.StabilizeLandingHandoff(
                ref data);
        }

        public static void RestoreNativeFlightFlags(ref Vehicle data)
        {
            UniversalFlyingCarController.RestoreFlightFlags(ref data);
        }

        public static void CommitPathReplacement(
            ref Vehicle data,
            ref uint supersededPath)
        {
            UniversalFlyingCarController.CommitFlightPathReplacement(
                ref data,
                ref supersededPath);
        }

        public static Quaternion LevelRotation(Quaternion rotation)
        {
            return UniversalFlyingCarController.LevelFlightRotation(
                rotation);
        }
    }
}
