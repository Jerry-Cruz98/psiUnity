namespace PsiIntegration
{
    using Microsoft.Psi.Interop.Transport;
    using System;
    using UnityEngine;

    using static PsiCaptureController;

    [RequireComponent(typeof(PsiCaptureController))]
    public abstract class DataStream<T> : MonoBehaviour, IDataStream
    {
        [SerializeField] protected PsiCaptureController _captureController;
        
        private TcpWriter<T> _tcpWriter;

        protected bool _isReadyToPublish => _tcpWriter != null && _captureController.CurrentState == State.Capturing;

        public virtual void Setup(TcpWriter<T> tcpWriter)
        {
            _tcpWriter = tcpWriter;
        }

        public virtual void Cleanup()
        {
            _tcpWriter?.Dispose();
            _tcpWriter = null;
        }

        public void Publish(T data, DateTime originatingTime = default)
        {
            if (_tcpWriter == null)
            {
                Debug.LogError("Data stream is not set up. Cannot publish data.");
                return;
            }

            if (_captureController.CurrentState != State.Capturing)
            {
                Debug.LogError("Psi pipeline is not set up. Cannot publish data.");
                return;
            }

            _tcpWriter.SendToNetwork(data, originatingTime);
        }
    }
}
