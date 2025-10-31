using Microsoft.Psi.Audio;
using Microsoft.Psi.Interop.Transport;
using Microsoft.Psi.MixedReality.StereoKit;
using System;
using System.Linq;
using UnityEngine;

using Microphone = UnityEngine.Microphone;

using static PsiIntegration.PsiCaptureController;

namespace PsiIntegration
{
    public class AudioStream : DataStream<AudioBuffer>
    {
        [SerializeField]
        [Tooltip("The name of the microphone device to record from. If not specified, the system's default microphone is used.")]
        private string _microphoneDevice;

        private bool _microphoneFound;
        private AudioClip _audioClip;
        private int _lastSamplePosition;

        private MicrophoneConfiguration _configuration;
        private WaveFormat _audioFormat;
        private bool _active;

        private int _frameSizeInBytes;
        private byte[] _frameBuffer;
        private int _frameBytesRemaining;
        private DateTime _lastOriginatingTime = DateTime.MinValue;

        private void Start()
        {
            _microphoneFound = CheckIfMicrophoneExists();
            if (!_microphoneFound)
                return;
            _configuration = new();
            _frameSizeInBytes = 16384;
            _audioFormat = _configuration.AudioFormat;
            _audioClip = Microphone.Start(_microphoneDevice, true, 10, (int)_audioFormat.SamplesPerSec);
        }

        private bool CheckIfMicrophoneExists()
        {
            bool found = Microphone.devices.Length > 0;
            if (found && !string.IsNullOrEmpty(_microphoneDevice))
                found = Microphone.devices.Contains(_microphoneDevice);
            return found;
        }

        public override void Setup(TcpWriter<AudioBuffer> tcpWriter)
        {
            base.Setup(tcpWriter);
            _lastSamplePosition = Microphone.GetPosition(_microphoneDevice);
            _frameBuffer = new byte[_frameSizeInBytes];
            _frameBytesRemaining = _frameSizeInBytes;
            _active = true;
        }

        public override void Cleanup()
        {
            base.Cleanup();
            _active = false;
        }

        private void Update()
        {
            if (_captureController.CurrentState != State.Capturing)
                return;

            int currentSamplePosition = Microphone.GetPosition(_microphoneDevice);
            int unreadSamples = currentSamplePosition - _lastSamplePosition;
            if (unreadSamples < 0)
                unreadSamples += _audioClip.samples;

            DateTime originatingTime = _captureController.PsiPipeline.GetCurrentTime();

            // Check if there are samples to capture.
            // Note that we wait for more than 1 unread sample to be available, otherwise the
            // GetData() method below does not work as expected.
            if (_microphoneFound && _active && Microphone.IsRecording(_microphoneDevice) && unreadSamples > 1)
            {

                // Ensure that the sample buffer is large enough
                float[] buffer = new float[unreadSamples * _audioClip.channels];

                // Read the audio samples
                if (_lastSamplePosition + unreadSamples <= _audioClip.samples)
                {
                    _audioClip.GetData(buffer, _lastSamplePosition);
                }
                else
                {
                    int tailSamples = _audioClip.samples - _lastSamplePosition;
                    int headSamples = buffer.Length - tailSamples;

                    if (tailSamples > 0)
                    {
                        // Read from tail into start of buffer
                        _audioClip.GetData(buffer, _lastSamplePosition);
                    }

                    // Read from beginning into offset in buffer
                    float[] headTemp = new float[headSamples];
                    _audioClip.GetData(headTemp, 0);
                    Array.Copy(headTemp, 0, buffer, tailSamples, headSamples);
                }
                int samples = unreadSamples;
                _lastSamplePosition = currentSamplePosition;

                // Convert to bytes and post the AudioBuffer
                byte[] audio = new byte[samples * _audioFormat.BitsPerSample / 8];
                unsafe
                {
                    fixed (void* src = buffer, dst = audio)
                    {
                        Buffer.MemoryCopy(src, dst, audio.Length, audio.Length);
                    }
                }

                AudioBuffer initialAudioBuffer = new AudioBuffer(audio, _audioFormat);
                int messageBytesRemaining = initialAudioBuffer.Length;
                while (messageBytesRemaining > 0)
                {
                    int bytesToCopy = Math.Min(_frameBytesRemaining, messageBytesRemaining);
                    Array.Copy(initialAudioBuffer.Data, initialAudioBuffer.Length - messageBytesRemaining, _frameBuffer, _frameBuffer.Length - _frameBytesRemaining, bytesToCopy);
                    messageBytesRemaining -= bytesToCopy;
                    _frameBytesRemaining -= bytesToCopy;
                    if (_frameBytesRemaining == 0)
                    {
                        // Compute the originating time of the frame
                        DateTime frameOriginatingTime = originatingTime.AddTicks(
                            -(long)(TimeSpan.TicksPerSecond * messageBytesRemaining / initialAudioBuffer.Format.AvgBytesPerSec));

                        // Fixup potential out of order timestamps where successive audio buffer timestamps
                        // drastically overlap. This could be indicative of a system time adjustment having
                        // occurred between captured audio buffers.
                        if (frameOriginatingTime <= _lastOriginatingTime)
                        {
                            frameOriginatingTime = _lastOriginatingTime.AddTicks(1); // add tick to avoid time collision
                        }

                        _lastOriginatingTime = frameOriginatingTime;

                        // Post the completed frame
                        Publish(new AudioBuffer(_frameBuffer, initialAudioBuffer.Format), frameOriginatingTime);

                        // Reset the frame
                        _frameBytesRemaining = _frameSizeInBytes;
                    }
                }
            }
        }
    }
}
