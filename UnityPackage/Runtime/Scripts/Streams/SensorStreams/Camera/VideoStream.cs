using MathNet.Numerics.LinearAlgebra;
using MathNet.Spatial.Euclidean;
using Microsoft.Psi;
using Microsoft.Psi.Calibration;
using Microsoft.Psi.Imaging;
using Microsoft.Psi.Interop.Transport;
using Microsoft.Psi.MixedReality;
using Microsoft.Psi.Spatial.Euclidean;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

using Application = UnityEngine.WSA.Application;

#if ENABLE_WINMD_SUPPORT
using Microsoft.Psi.MixedReality.MediaCapture;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using Windows.Media.Devices;
using Windows.Media.MediaProperties;
#endif

namespace PsiIntegration
{
    public class VideoStream : DataStream<EncodedImageCameraView>
    {
        // see https://docs.microsoft.com/en-us/windows/mixed-reality/develop/platform-capabilities-and-apis/locatable-camera#hololens-2
        // for different possible modes, such as: 896x504 @30/15; 960x540 @30,15; 1128x636 @30,15; 1280x720 @30/15 etc.
        [SerializeField] private int _fps = 30;
        [SerializeField] private int _imageWidth = 896;
        [SerializeField] private int _imageHeight = 504;
        [SerializeField] private bool _continuousAutoFocus = true;
        [SerializeField] private bool _includeHolograms = true;

        private Task _initMediaCaptureTask;
        private Shared<EncodedImage> _sharedEncodedImage;

#if ENABLE_WINMD_SUPPORT
        private MediaCapture _mediaCapture;
        private MediaFrameReader _videoFrameReader;
        private PhotoVideoCameraConfiguration _cameraConfig;
#endif

        private void Start()
        {
#if ENABLE_WINMD_SUPPORT
            _cameraConfig = new()
            {
                VideoStreamSettings = new()
                {
                    FrameRate = _fps,
                    ImageWidth = _imageWidth,
                    ImageHeight = _imageHeight,
                    OutputEncodedImage = false,
                    OutputEncodedImageCameraView = true,
                    MixedRealityCapture = _includeHolograms ? new() : null
                },
                ContinuousAutoFocus = _continuousAutoFocus
            };
#endif
        }

        public override void Setup(TcpWriter<EncodedImageCameraView> tcpWriter)
        {
            base.Setup(tcpWriter);
            Application.InvokeOnUIThread(StartVideoCapture, false);
        }

        public override void Cleanup()
        {
            Application.InvokeOnUIThread(StopVideoCapture, false);
            _sharedEncodedImage = null;
            base.Cleanup();
        }

        private async void StartVideoCapture()
        {
#if ENABLE_WINMD_SUPPORT
            // Call this here to ensure that MediaCapture.InitializeAsync() is called from an STA thread (this
            // constructor must itself be called from an STA thread in order for this to be true). Calls from
            // an MTA thread may result in undefined behavior, per the following documentation:
            // https://docs.microsoft.com/en-us/uwp/api/windows.media.capture.mediacapture.initializeasync
            _initMediaCaptureTask = InitializeMediaCaptureAsync();
            await _initMediaCaptureTask;

            // Start the media frame reader for the Video stream, if configured
            if (_videoFrameReader != null)
            {
                var status = await _videoFrameReader.StartAsync();
                if (status != MediaFrameReaderStartStatus.Success)
                {
                    throw new InvalidOperationException($"Video stream media frame reader failed to start: {status}");
                }

                if (_cameraConfig.VideoStreamSettings.MixedRealityCapture != null)
                {
                    // Add the mixed-reality effect to the VideoRecord stream so we can capture the video with holograms.
                    // Note that this is done *after* capture has started, as outlined in the documentation here:
                    // https://docs.microsoft.com/en-us/windows/mixed-reality/develop/platform-capabilities-and-apis/mixed-reality-capture-for-developers#mrc-access-for-developers
                    await _mediaCapture.AddVideoEffectAsync(_cameraConfig.VideoStreamSettings.MixedRealityCapture, MediaStreamType.VideoRecord);
                }

                // Subscribe to the FrameArrived event, which is whenever a new Video frame is available.
                // The frame image, pose and intrinsics are then handled by this function.
                _videoFrameReader.FrameArrived += OnVideoFrameReceived;
            }

            if (!_cameraConfig.ContinuousAutoFocus)
            {
                // Turn off the auto-focus. Instead, focus once and then maintain that value.
                var focusControl = _mediaCapture.VideoDeviceController.FocusControl;
                await focusControl.UnlockAsync();
                focusControl.Configure(new() { Mode = FocusMode.Single });
                await focusControl.FocusAsync();
                await focusControl.LockAsync();
            }
#endif
        }

        private async void StopVideoCapture()
        {
#if ENABLE_WINMD_SUPPORT
            // ensure resources aren't disposed during initialization task
            _initMediaCaptureTask.Wait();

            if (_videoFrameReader != null)
            {
                _videoFrameReader.FrameArrived -= OnVideoFrameReceived;

                await _videoFrameReader.StopAsync();
                _videoFrameReader.Dispose();
                _videoFrameReader = null;
            }

            if (_mediaCapture != null)
            {
                _mediaCapture.Dispose();
                _mediaCapture = null;
            }
#endif
        }

        /// <summary>
        /// Initializes the MediaCapture object and creates the MediaFrameReaders for the configured capture streams.
        /// </summary>
        /// <returns>A task representing the asynchronous operation.</returns>
        private async Task InitializeMediaCaptureAsync()
        {
#if ENABLE_WINMD_SUPPORT
            // Try to find the media capture settings for the requested capture configuration
            var settings = await CreateMediaCaptureSettingsAsync();

            // If we couldn't create the settings, retrieve and print all the supported capture modes
            if (settings == null)
            {
                var supportedModes = await GetSupportedMediaCaptureModesAsync();

                // Pretty-print the list of supported modes
                var msg = new StringBuilder();
                msg.AppendLine("No media frame source group was found that matched the requested capture parameters. Please select from the following profiles and resolutions:");
                foreach (var profileModes in supportedModes.GroupBy(x => x.Profile.Id))
                {
                    msg.AppendLine($"Profile: {profileModes.Key}");
                    foreach (var mode in profileModes
                        .OrderByDescending(x => x.Type)
                        .ThenByDescending(x => x.Description.Width)
                        .ThenBy(x => x.Description.FrameRate))
                    {
                        msg.AppendLine($"    {mode.Type}: {mode.Description.Width}x{mode.Description.Height} @ {mode.Description.FrameRate}fps");
                    }

                    msg.AppendLine();
                }

                msg.AppendLine("If capturing both the Video and Preview streams, the requested resolutions must both be supported by the same profile.");

                // Display the list of supported modes in the exception message
                throw new InvalidOperationException(msg.ToString());
            }

            var selectedSourceGroup = settings.SourceGroup;

            // Initialize the MediaCapture object
            _mediaCapture = new();
            await _mediaCapture.InitializeAsync(settings);

            // Create the MediaFrameReader for the Video stream
            if (_cameraConfig.VideoStreamSettings != null)
            {
                _videoFrameReader = await CreateMediaFrameReaderAsync(
                    selectedSourceGroup,
                    _cameraConfig.VideoStreamSettings.ImageWidth,
                    _cameraConfig.VideoStreamSettings.ImageHeight,
                    _cameraConfig.VideoStreamSettings.FrameRate,
                    _cameraConfig.VideoStreamSettings.OutputEncodedImage || _cameraConfig.VideoStreamSettings.OutputEncodedImageCameraView ? MediaEncodingSubtypes.Nv12 : MediaEncodingSubtypes.Bgra8,
                    MediaStreamType.VideoRecord);

                if (_videoFrameReader == null)
                {
                    throw new InvalidOperationException("Could not create a frame reader for the requested video settings.");
                }
            }
#endif
        }

#if ENABLE_WINMD_SUPPORT
        /// <summary>
        /// Gets all the supported media capture modes supported by the current device.
        /// </summary>
        /// <returns>A list of supported media capture modes (profile and description).</returns>
        private async Task<List<(MediaStreamType Type, MediaCaptureVideoProfile Profile, MediaCaptureVideoProfileMediaDescription Description)>> GetSupportedMediaCaptureModesAsync()
        {
            var supportedModes = new List<(MediaStreamType Type, MediaCaptureVideoProfile Profile, MediaCaptureVideoProfileMediaDescription Description)>();
            var mediaFrameSourceGroups = await MediaFrameSourceGroup.FindAllAsync();
            foreach (var mediaFrameSourceGroup in mediaFrameSourceGroups)
            {
                var knownProfiles = MediaCapture.FindAllVideoProfiles(mediaFrameSourceGroup.Id);

                // Search for Video and Preview stream types
                foreach (var knownProfile in knownProfiles)
                {
                    foreach (var knownDesc in knownProfile.SupportedRecordMediaDescription)
                    {
                        supportedModes.Add((MediaStreamType.VideoRecord, knownProfile, knownDesc));
                    }

                    foreach (var knownDesc in knownProfile.SupportedPreviewMediaDescription)
                    {
                        supportedModes.Add((MediaStreamType.VideoPreview, knownProfile, knownDesc));
                    }
                }
            }

            return supportedModes;
        }

        /// <summary>
        /// Creates the initialization settings for the MediaCapture object that will support
        /// all the requested capture settings specified in the configuration object. This method
        /// will iterate through all the device's video capture profiles to find one that supports
        /// the requested capture frame dimensions and frame rate. If both Video and Preview streams
        /// are selected (e.g. for simultaneous mixed reality capture), then the selected profile must
        /// support the capture modes for both streams.
        /// </summary>
        /// <returns>
        /// A MediaCaptureInitializationSettings object for the first profile that satisfies all the
        /// requested capture settings in the configuration object, or null if no such profile was found.
        /// </returns>
        private async Task<MediaCaptureInitializationSettings> CreateMediaCaptureSettingsAsync()
        {
            MediaFrameSourceGroup selectedSourceGroup = null;
            MediaCaptureVideoProfile profile = null;
            MediaCaptureVideoProfileMediaDescription videoDesc = null;
            MediaCaptureVideoProfileMediaDescription previewDesc = null;

            var mediaFrameSourceGroups = await MediaFrameSourceGroup.FindAllAsync();

            // Search all source groups
            foreach (var mediaFrameSourceGroup in mediaFrameSourceGroups)
            {
                // Search for a profile that supports the requested capture modes
                var knownProfiles = MediaCapture.FindAllVideoProfiles(mediaFrameSourceGroup.Id);
                foreach (var knownProfile in knownProfiles)
                {
                    // If a video stream capture mode was specified
                    if (_cameraConfig.VideoStreamSettings != null)
                    {
                        // Clear any partial matches and continue searching
                        profile = null;
                        videoDesc = null;
                        selectedSourceGroup = null;

                        // Search the supported video (recording) modes for the requested resolution and frame rate
                        foreach (var knownDesc in knownProfile.SupportedRecordMediaDescription)
                        {
                            if (knownDesc.Width == _cameraConfig.VideoStreamSettings.ImageWidth &&
                                knownDesc.Height == _cameraConfig.VideoStreamSettings.ImageHeight &&
                                knownDesc.FrameRate == _cameraConfig.VideoStreamSettings.FrameRate)
                            {
                                // Found a match for video. Need to also match the requested preview mode (if any)
                                // within the same profile and source group, otherwise we have to keep searching.
                                profile = knownProfile;
                                videoDesc = knownDesc;
                                selectedSourceGroup = mediaFrameSourceGroup;
                                break;
                            }
                        }

                        if (profile == null)
                        {
                            // This profile does not support the requested video stream capture parameters - try the next profile
                            continue;
                        }
                    }

                    // If a preview stream capture mode was specified
                    if (_cameraConfig.PreviewStreamSettings != null)
                    {
                        // Clear any partial matches and continue searching
                        profile = null;
                        previewDesc = null;
                        selectedSourceGroup = null;

                        // Search the supported preview modes for the requested resolution and frame rate
                        foreach (var knownDesc in knownProfile.SupportedPreviewMediaDescription)
                        {
                            if (knownDesc.Width == _cameraConfig.PreviewStreamSettings.ImageWidth &&
                                knownDesc.Height == _cameraConfig.PreviewStreamSettings.ImageHeight &&
                                knownDesc.FrameRate == _cameraConfig.PreviewStreamSettings.FrameRate)
                            {
                                // Found a match
                                profile = knownProfile;
                                previewDesc = knownDesc;
                                selectedSourceGroup = mediaFrameSourceGroup;
                                break;
                            }
                        }

                        if (profile == null)
                        {
                            // This profile does not support the requested preview mode - try the next profile
                            continue;
                        }
                    }

                    if (profile != null)
                    {
                        // Found a valid profile that supports the requested capture settings
                        return new MediaCaptureInitializationSettings
                        {
                            VideoProfile = profile,
                            RecordMediaDescription = videoDesc,
                            PreviewMediaDescription = previewDesc,
                            VideoDeviceId = selectedSourceGroup.Id,
                            StreamingCaptureMode = StreamingCaptureMode.Video,
                            MemoryPreference = MediaCaptureMemoryPreference.Cpu,
                            SharingMode = MediaCaptureSharingMode.ExclusiveControl,
                            SourceGroup = selectedSourceGroup,
                        };
                    }
                }
            }

            // No matching settings were found
            return null;
        }

        /// <summary>
        /// Creates a MediaFrameReader from the media source group for the given target capture settings.
        /// </summary>
        /// <param name="sourceGroup">The media source group.</param>
        /// <param name="targetWidth">The requested capture frame width.</param>
        /// <param name="targetHeight">The requested capture frame height.</param>
        /// <param name="targetFrameRate">The requested capture frame rate.</param>
        /// <param name="targetSubtype">The requested media encoding subtype.</param>
        /// <param name="targetStreamType">The requested capture stream type.</param>
        /// <returns>A task representing the asynchronous operation.</returns>
        private async Task<MediaFrameReader> CreateMediaFrameReaderAsync(MediaFrameSourceGroup sourceGroup, int targetWidth, int targetHeight, int targetFrameRate, string targetSubtype, MediaStreamType targetStreamType)
        {
            // Search all color frame sources of the requested stream type (Video or Preview)
            foreach (var sourceInfo in sourceGroup.SourceInfos
                .Where(si => si.SourceKind == MediaFrameSourceKind.Color && si.MediaStreamType == targetStreamType))
            {
                var frameSource = _mediaCapture.FrameSources[sourceInfo.Id];

                // Check if the frame source supports the requested format
                foreach (var format in frameSource.SupportedFormats)
                {
                    int frameRate = (int)Math.Round((double)format.FrameRate.Numerator / format.FrameRate.Denominator);
                    if (format.VideoFormat.Width == targetWidth &&
                        format.VideoFormat.Height == targetHeight &&
                        frameRate == targetFrameRate)
                    {
                        // Found a frame source for the requested format - create the frame reader
                        await frameSource.SetFormatAsync(format);
                        return await _mediaCapture.CreateFrameReaderAsync(frameSource, targetSubtype);
                    }
                }
            }

            // No frame source was found for the requested format
            return null;
        }
        
        /// <summary>
        /// Handles the FrameArrived event of the MediaFrameReader.
        /// </summary>
        private void OnVideoFrameReceived(MediaFrameReader sender, MediaFrameArrivedEventArgs args)
        {
            using var frame = sender.TryAcquireLatestFrame();
            if (frame != null && _isReadyToPublish)
            {
                var streamSettings = _cameraConfig.VideoStreamSettings;

                // Convert frame QPC time to pipeline time
                var frameTimestamp = frame.SystemRelativeTime.Value.Ticks;
                var originatingTime = _captureController.PsiPipeline.GetCurrentTimeFromElapsedTicks(frameTimestamp);

                // Compute the camera intrinsics if needed
                var cameraIntrinsics = default(ICameraIntrinsics);
                if (streamSettings.OutputCameraIntrinsics || streamSettings.OutputImageCameraView || streamSettings.OutputEncodedImageCameraView)
                {
                    cameraIntrinsics = GetCameraIntrinsics(frame);
                }

                // Compute the camera pose if needed
                var cameraPose = default(CoordinateSystem);
                if (streamSettings.OutputPose || streamSettings.OutputImageCameraView || streamSettings.OutputEncodedImageCameraView)
                {
                    // Convert the frame coordinate system to world pose in psi basis
                    // TODO: Needs to be implemented for Unity, currently utilizes dummy placeholder pose
                    cameraPose = new();//frame.CoordinateSystem?.TryConvertSpatialCoordinateSystemToPsiCoordinateSystem();
                }

                if (streamSettings.OutputEncodedImage || streamSettings.OutputEncodedImageCameraView)
                {
                    // Accessing the VideoMediaFrame.SoftwareBitmap property creates a strong reference
                    // which needs to be Disposed, per the remarks here:
                    // https://docs.microsoft.com/en-us/uwp/api/windows.media.capture.frames.mediaframereference?view=winrt-19041#remarks
                    using var frameBitmap = frame.VideoMediaFrame.SoftwareBitmap;
                    if (_sharedEncodedImage == null)
                        _sharedEncodedImage = EncodedImagePool.GetOrCreate(frameBitmap.PixelWidth, frameBitmap.PixelHeight, PixelFormat.BGRA_32bpp);

                    // Copy bitmap data into the shared encoded image
                    unsafe
                    {
                        using var input = frameBitmap.LockBuffer(BitmapBufferAccessMode.Read);
                        using var inputReference = input.CreateReference();
                        ((UnsafeNative.IMemoryBufferByteAccess)inputReference).GetBuffer(out byte* imageData, out uint size);

                        // Copy NV12-encoded bytes directly (leaving room for 4-byte header)
                        _sharedEncodedImage.Resource.CopyFrom((IntPtr)imageData, 4, (int)size);

                        // Add NV12 header to identify encoding
                        var buffer = _sharedEncodedImage.Resource.GetBuffer();
                        buffer[0] = (byte)'N';
                        buffer[1] = (byte)'V';
                        buffer[2] = (byte)'1';
                        buffer[3] = (byte)'2';
                    }

                    // Post the encoded image camera view stream if requested
                    if (streamSettings.OutputEncodedImageCameraView)
                    {
                        using var encodedImageCameraView = new EncodedImageCameraView(_sharedEncodedImage, cameraIntrinsics, cameraPose);
                        Publish(encodedImageCameraView, originatingTime);
                    }
                }
            }
        }

        /// <summary>
        /// Extracts the camera intrinsics from the supplied frame.
        /// </summary>
        /// <param name="frame">The frame from which to extract the camera intrinsics.</param>
        /// <returns>The camera intrinsics.</returns>
        private CameraIntrinsics GetCameraIntrinsics(MediaFrameReference frame)
        {
            var intrinsics = frame.VideoMediaFrame.CameraIntrinsics;

            var transform = Matrix<double>.Build.Dense(3, 3);
            transform[0, 0] = intrinsics.FocalLength.X;
            transform[1, 1] = intrinsics.FocalLength.Y;
            transform[0, 2] = intrinsics.PrincipalPoint.X;
            transform[1, 2] = intrinsics.PrincipalPoint.Y;
            transform[2, 2] = 1;

            var radialDistortion = Vector<double>.Build.Dense(6, 0);
            radialDistortion[0] = intrinsics.RadialDistortion.X;
            radialDistortion[1] = intrinsics.RadialDistortion.Y;
            radialDistortion[2] = intrinsics.RadialDistortion.Z;

            var tangentialDistortion = Vector<double>.Build.Dense(2, 0);
            tangentialDistortion[0] = intrinsics.TangentialDistortion.X;
            tangentialDistortion[1] = intrinsics.TangentialDistortion.Y;

            return new CameraIntrinsics(
                (int)intrinsics.ImageWidth,
                (int)intrinsics.ImageHeight,
                transform,
                radialDistortion,
                tangentialDistortion);
        }
#endif
    }
}
