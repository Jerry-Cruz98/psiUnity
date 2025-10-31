using HoloLensCaptureInterop;
using Microsoft.Psi;
using Microsoft.Psi.Interop.Rendezvous;
using Microsoft.Psi.Interop.Serialization;
using Microsoft.Psi.Interop.Transport;
using Microsoft.Psi.Remoting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

#if ENABLE_WINMD_SUPPORT
using Windows.Storage;
#endif

namespace PsiIntegration
{
    /// <summary>
    /// Controller base used to stream data to the accompanying HoloLensCaptureServer.
    /// </summary>
    public abstract class PsiCaptureController : MonoBehaviour
    {
        // name and version number shared by capture app and server to ensure compatiblity.
        private const string AppName = "HoloLensCaptureApp";
        private const string Version = "v1";
        public string CaptureServerAddress { get => _captureServerAddress; }

        [SerializeField]
        [Tooltip("The IP address of the capture server to connect to. If not provided, it will be loaded from the value stored in CaptureServerIP.txt")]
        private string _captureServerAddress;

        public enum State
        {
            WaitingToStart, // showing menu to Start / Exit
            ConstructPipeline, // construct pipeline to capture
            ConstructingPipeline, // constructing the pipeline
            CalibrateCameras, // calibrate the cameras
            CalibratingCameras, // camera calibration in progress
            ConnectToCaptureServer, // connect to the capture server
            WaitingForCaptureServer, // wating for capture server to connect
            Capturing, // pipeline running and capturing streams
            StoppingPipeline, // stopping pipeline
            Exited, // app has exited
        }

        public Pipeline PsiPipeline { get; private set; }
        public bool IsPipelineRunning { get; private set; }
        private Rendezvous.Process _captureServerProcess;
        private Rendezvous.Process _headsetProcess;
        private string _headsetAddress;
        public State CurrentState { get; private set; }

        private TcpSource<(float, float)> _serverHeartbeat;
        public DateTime LastServerHeartBeat { get; private set; }

        public float VideoFps { get; private set; }
        public float DepthFps { get; private set; }

        private readonly List<IDataStream> _activeDataStreams = new();

        public string ErrorMessage { get; private set; }

        protected virtual void Start()
        {
            PsiPipeline = default;
            _captureServerProcess = default;
            CurrentState = State.WaitingToStart;
            LastServerHeartBeat = DateTime.MaxValue;
            ResetServerFps();
            ErrorMessage = string.Empty;

            if (string.IsNullOrEmpty(_captureServerAddress))
                Task.Run(() => LoadCaptureServerAddressFromFile().GetAwaiter().GetResult());
        }

        private void OnApplicationQuit()
        {
            CurrentState = State.Exited;
        }

        private void OnDestroy()
        {
            PsiPipeline?.Dispose();
        }

        private void Update()
        {
            switch (CurrentState)
            {
                case State.CalibrateCameras:
                    CurrentState = State.CalibratingCameras;
                    PerformCameraCalibrationTasks();
                    break;
                case State.ConnectToCaptureServer:
                    CurrentState = State.WaitingForCaptureServer;
                    Task.Run(() =>
                    {
                        // Create the rendezvous client and process
                        var rendezvousClient = new RendezvousClient(_captureServerAddress);
                        var remoteClock = new RemoteClockExporter();

                        void ResetState()
                        {
                            rendezvousClient?.Rendezvous.TryRemoveProcess(AppName);
                            rendezvousClient?.Dispose();
                            remoteClock?.Dispose();
                            _captureServerProcess = null;
                            _headsetProcess = null;
                            _headsetAddress = string.Empty;
                            ErrorMessage = null;
                            CurrentState = State.WaitingToStart;
                            LastServerHeartBeat = DateTime.MaxValue;
                            IsPipelineRunning = false;
                        }

                        AppDomain.CurrentDomain.ProcessExit += (_, _) => ResetState();

                        PsiPipeline.PipelineRun += (_, _) => IsPipelineRunning = true;

                        PsiPipeline.PipelineExceptionNotHandled += (_, ex) =>
                        {
                            Debug.LogError($"Pipeline Error:");
                            Debug.LogException(ex.Exception);
                            ResetState();
                        };

                        PsiPipeline.PipelineCompleted += (_, _) => ResetState();

                        try
                        {
                            rendezvousClient.Start();
                        }
                        catch (Exception ex)
                        {
                            ErrorMessage = ex.Message;
                            Debug.LogException(ex);
                        }

                        if (rendezvousClient.IsActive)
                        {
                            rendezvousClient.Connected.WaitOne();
                            rendezvousClient.Rendezvous.TryRemoveProcess(AppName); // in case a previous instance crashed

                            _headsetAddress = rendezvousClient.ClientAddress;

                            _headsetProcess = new Rendezvous.Process(AppName, Version);

                            // Sync clocks
                            _headsetProcess.AddEndpoint(remoteClock.ToRendezvousEndpoint(_headsetAddress));

                            SetupStreams();

                            rendezvousClient.Rendezvous.ProcessAdded += (_, process) =>
                            {
                                if (process.Name == "HoloLensCaptureServer")
                                {
                                    if (process.Version != Version)
                                    {
                                        throw new Exception($"Connection received from unexpected version of HoloLensCaptureServer (expected {Version}, actual {process.Version}).");
                                    }

                                    _captureServerProcess = process;
                                }
                            };

                            rendezvousClient.Rendezvous.ProcessRemoved += (_, process) =>
                            {
                                if (process.Name == "HoloLensCaptureServer")
                                {
                                    ResetState();
                                }
                            };

                            rendezvousClient.Rendezvous.TryAddProcess(_headsetProcess);
                        }
                    });
                    break;
                case State.WaitingForCaptureServer:
                    if (_captureServerProcess != default)
                    {
                        // Get the server heartbeat stream from the rendezvous server
                        foreach (var endpoint in _captureServerProcess.Endpoints)
                        {
                            if (endpoint is Rendezvous.TcpSourceEndpoint tcpEndpoint)
                            {
                                foreach (var stream in tcpEndpoint.Streams)
                                {
                                    if (stream.StreamName == $"ServerHeartbeat")
                                    {
                                        // note: using captureServerAddress -- ignoring tcpEndpoint.Host (0.0.0.0)
                                        _serverHeartbeat = new TcpSource<(float, float)>(PsiPipeline, _captureServerAddress, tcpEndpoint.Port, Serialization.HeartbeatFormat());
                                        _serverHeartbeat.OnUpdateReceived += OnHeartBeatReceived;
                                        _serverHeartbeat.Start();

                                        // Run the pipeline
                                        PsiPipeline.PipelineExceptionNotHandled += (_, e) =>
                                        {
                                            ErrorMessage = e.Exception.Message;
                                            Debug.LogException(e.Exception);
                                        };
                                        PsiPipeline.RunAsync();
                                        CurrentState = State.Capturing;
                                    }
                                }
                            }
                            else
                            {
                                throw new Exception("Unexpected endpoint type.");
                            }
                        }
                    }
                    break;
                default:
                    break;
            }
        }

        private async Task LoadCaptureServerAddressFromFile()
        {
#if ENABLE_WINMD_SUPPORT
            try
            {
                var folder = KnownFolders.DocumentsLibrary;
                var config = await folder.GetFileAsync("CaptureServerIP.txt");
                _captureServerAddress = await FileIO.ReadTextAsync(config);
            }
            catch (FileNotFoundException)
            {
#endif
            _captureServerAddress = "0.0.0.0";
#if ENABLE_WINMD_SUPPORT
            }
#endif
        }

        protected virtual void PerformCameraCalibrationTasks()
        {
            CurrentState = State.ConnectToCaptureServer;
        }

        protected void SetupStream<T>(DataStream<T> stream, string streamName, int port, IFormatSerializer<T> serializer, bool supportedInEditor = true, string readableStreamType = null)
        {

            // Publish streams to the rendezvous process
            TcpWriter<T> Write<T>(string name, int port, IFormatSerializer<T> serializer)
            {
                var tcpWriter = new TcpWriter<T>(PsiPipeline, port, serializer);
                _headsetProcess.AddEndpoint(tcpWriter.ToRendezvousEndpoint<T>(_headsetAddress, name));
                return tcpWriter;
            }

#if UNITY_EDITOR
            if (!supportedInEditor)
            {
                Debug.LogWarning($"{readableStreamType ?? stream.GetType().ToString()} is not supported in the Unity Editor. Skipping \"{streamName}\" stream...");
                return;
            }
#endif
            stream.Setup(Write(streamName, port, serializer));
            _activeDataStreams.Add(stream);
        }

        protected abstract void SetupStreams();

        public void SetCaptureServerAddress(string ipAddress)
        {
            if (CurrentState != State.WaitingToStart)
            {
                Debug.LogWarning("Cannot change Capture Server Address while the pipeline is running or being constructed.");
                return;
            }
            _captureServerAddress = ipAddress;
        }

        public void Connect()
        {
            CurrentState = State.ConstructingPipeline;
            Task.Run(() =>
            {
                PsiPipeline = Pipeline.Create();
                CurrentState = ShouldCalibrateCameras() ? State.CalibrateCameras : State.ConnectToCaptureServer;
            });
        }

        protected virtual bool ShouldCalibrateCameras() => false;

        public void Disconnect()
        {
            CurrentState = State.StoppingPipeline;
            Task.Run(() =>
            {
                _serverHeartbeat.OnUpdateReceived -= OnHeartBeatReceived;
                _serverHeartbeat.Stop();
                _activeDataStreams.ForEach(stream => stream.Cleanup());
                _activeDataStreams.Clear();
                PsiPipeline.Dispose();
                PsiPipeline = null;
            });
        }

        public void ResetServerFps()
        {
            VideoFps = 0f;
            DepthFps = 0f;
        }

        private void OnHeartBeatReceived((float, float) fps, DateTime timestamp)
        {
            (VideoFps, DepthFps) = fps;
            LastServerHeartBeat = timestamp;
        }
    }
}
