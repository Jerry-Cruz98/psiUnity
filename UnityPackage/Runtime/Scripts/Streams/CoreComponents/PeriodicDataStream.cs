namespace PsiIntegration
{
    using Microsoft.Psi.Interop.Transport;
    using System.Collections;
    using UnityEngine;

    using static PsiCaptureController;

    public abstract class PeriodicDataStream<T> : DataStream<T>
    {
        [SerializeField]
        [Tooltip("The frequency at which data should be published, in seconds.")]
        private float _publishingInterval;

        protected abstract float _defaultInterval { get; }
        private bool _shouldStartPublishingLoop;
        private bool _shouldStopPublishingLoop;
        private Coroutine _publishingCoroutine;

        public override void Setup(TcpWriter<T> tcpWriter)
        {
            base.Setup(tcpWriter);
            _shouldStartPublishingLoop = true;
        }

        private void Update()
        {
            if (_shouldStartPublishingLoop)
            {
                _publishingCoroutine = StartCoroutine(StartPublishingData());
                _shouldStartPublishingLoop = false;
            }

            if (_shouldStopPublishingLoop)
            {
                if (_publishingCoroutine != null)
                {
                    StopCoroutine(_publishingCoroutine);
                    _publishingCoroutine = null;
                }
                _shouldStopPublishingLoop = false;
            }
        }

        protected abstract T GenerateDataPoint();

        private IEnumerator StartPublishingData()
        {
            yield return new WaitUntil(() => _captureController.CurrentState == State.Capturing);

            while (_captureController.CurrentState == State.Capturing)
            {
                yield return new WaitForSeconds(_publishingInterval);
                Publish(GenerateDataPoint());
            }
            _publishingCoroutine = null;
        }

        public override void Cleanup()
        {
            if (_publishingCoroutine != null)
            {
                _shouldStopPublishingLoop = true;
                while (_shouldStopPublishingLoop) { }
            }
            base.Cleanup();
        }

        protected virtual void Reset()
            => _publishingInterval = _defaultInterval;
    }
}

