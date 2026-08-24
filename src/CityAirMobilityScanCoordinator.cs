using System;
using System.Collections.Generic;
using ScratchyBald.CitiesSkylines.Shared;
using UnityEngine;

namespace CityAirMobility
{
    internal static class CityAirMobilityScanCoordinator
    {
        public const string OwnerId = "CityAirMobility";

        private static bool _available;
        private static bool _registered;
        private static bool _failureLogged;
        private static bool _hasPumpedUnityFrame;
        private static int _lastPumpedUnityFrame;
        private static int _pendingRequests;
        private static readonly List<PendingRequest> PendingRequests =
            new List<PendingRequest>();

        private const uint SimulationPumpUnityFrameInterval = 4u;

        private sealed class PendingRequest
        {
            public Action<Exception> Failed;
            public bool Settled;
        }

        public static bool HasPendingRequest
        {
            get { return _pendingRequests > 0; }
        }

        public static void Initialize()
        {
            _available = false;
            _registered = false;
            _failureLogged = false;
            _hasPumpedUnityFrame = false;
            _lastPumpedUnityFrame = 0;
            _pendingRequests = 0;
            PendingRequests.Clear();
            try
            {
                ScratchysScanManager.Initialize(
                    OwnerId,
                    delegate
                    {
                        return CityAirMobilitySettings.AdvancedDiagnostics;
                    });
                _registered = true;
                _available = true;
                Debug.Log(
                    "[CityAirMobility] Scratchy's Scan Manager registered;"
                    + " active-road, ambulance and cargo-fleet discovery"
                    + " will use"
                    + " simulation-thread maintenance requests.");
            }
            catch (Exception exception)
            {
                LogFallback(
                    "initialization failed",
                    exception);
            }
        }

        public static bool TryQueue(
            string requestId,
            Func<bool> step,
            Action completed,
            Action<Exception> failed,
            out string ticket)
        {
            ticket = null;
            if (!_available)
                return false;

            try
            {
                PendingRequest request = new PendingRequest
                {
                    Failed = failed
                };
                Action managedCompleted = delegate
                {
                    if (CompleteRequest(request) && completed != null)
                        completed();
                };
                Action<Exception> managedFailed = delegate(Exception exception)
                {
                    if (CompleteRequest(request) && failed != null)
                        failed(exception);
                };
                ticket = ScratchysScanManager.QueueSimulationThreadScan(
                    OwnerId,
                    requestId,
                    ScratchysScanManager.MaintenancePriority,
                    step,
                    managedCompleted,
                    managedFailed);
                if (string.IsNullOrEmpty(ticket))
                    return false;

                PendingRequests.Add(request);
                _pendingRequests++;
                return true;
            }
            catch (Exception exception)
            {
                AbandonBrokerAndResumeLocally(
                    "request submission failed for " + requestId,
                    exception);
                return false;
            }
        }

        public static void PumpSimulationThread()
        {
            if (!_available)
                return;

            int unityFrame = Time.frameCount;
            if (_hasPumpedUnityFrame)
            {
                uint elapsedUnityFrames = unchecked(
                    (uint)(unityFrame - _lastPumpedUnityFrame));
                if (elapsedUnityFrames < SimulationPumpUnityFrameInterval)
                    return;
            }

            _hasPumpedUnityFrame = true;
            _lastPumpedUnityFrame = unityFrame;
            try
            {
                ScratchysScanManager.PumpSimulationThread();
            }
            catch (Exception exception)
            {
                AbandonBrokerAndResumeLocally(
                    "simulation-thread pump failed",
                    exception);
            }
        }

        public static void Shutdown()
        {
            if (_registered)
            {
                try
                {
                    ScratchysScanManager.CancelOwner(OwnerId);
                }
                catch (Exception exception)
                {
                    LogFallback(
                        "level-unload cancellation failed",
                        exception);
                }
            }

            _available = false;
            _registered = false;
            _hasPumpedUnityFrame = false;
            _lastPumpedUnityFrame = 0;
            _pendingRequests = 0;
            PendingRequests.Clear();
        }

        private static bool CompleteRequest(PendingRequest request)
        {
            if (request == null || request.Settled)
                return false;

            request.Settled = true;
            PendingRequests.Remove(request);
            if (_pendingRequests > 0)
                _pendingRequests--;
            return true;
        }

        private static void AbandonBrokerAndResumeLocally(
            string operation,
            Exception exception)
        {
            _available = false;
            LogFallback(operation, exception);

            if (_registered)
            {
                try
                {
                    ScratchysScanManager.CancelOwner(OwnerId);
                }
                catch (Exception cancellationException)
                {
                    LogFallback(
                        "failed-request cancellation failed",
                        cancellationException);
                }
                _registered = false;
            }

            PendingRequest[] abandoned = PendingRequests.ToArray();
            PendingRequests.Clear();
            _pendingRequests = 0;
            for (int index = 0; index < abandoned.Length; index++)
            {
                PendingRequest request = abandoned[index];
                if (request == null || request.Settled)
                    continue;

                request.Settled = true;
                if (request.Failed == null)
                    continue;
                try
                {
                    request.Failed(exception);
                }
                catch (Exception fallbackException)
                {
                    Debug.LogError(
                        "[CityAirMobility] Local scan fallback failed after "
                        + operation
                        + ": "
                        + fallbackException);
                }
            }
        }

        private static void LogFallback(
            string operation,
            Exception exception)
        {
            if (_failureLogged)
                return;

            _failureLogged = true;
            Debug.LogWarning(
                "[CityAirMobility] Scratchy's Scan Manager "
                + operation
                + "; CAM will preserve its existing local scheduler."
                + " exception="
                + exception);
        }
    }
}
