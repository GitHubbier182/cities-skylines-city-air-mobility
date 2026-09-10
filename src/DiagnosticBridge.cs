namespace CityAirMobility
{
    // Optional simulation-thread reader. No mutation, binding or cleanup.
    public static class DiagnosticBridge
    {
        public static string DescribeVehicle(ushort vehicleId)
        {
            VehicleManager manager = VehicleManager.instance;
            if (manager == null || vehicleId == 0
                || vehicleId >= manager.m_vehicles.m_buffer.Length)
                return "camState=unavailable";
            ref Vehicle data = ref manager.m_vehicles.m_buffer[vehicleId];
            return FlyingCarFlightRegistry.DescribeDiagnosticState(vehicleId, ref data)
                + CargoDroneController.DescribeDiagnosticState(vehicleId, ref data);
        }
    }
}
