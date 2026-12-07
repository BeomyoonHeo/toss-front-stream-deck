using System.IO;
using System.Runtime.InteropServices;
using static TFDeck.WinSystem.MediaFoundation;

namespace TFDeck.WinSystem;

public sealed partial class ScreenMirror
{
    /// <summary>
    /// Media Foundation 의 H.264 소프트웨어 인코더를 바로 부른다. 지연이 적은 방식이라 장면 하나를 넣으면 프레임 하나가 바로 나온다.
    /// B 프레임 없이(보낸 순서가 보여 줄 순서) 만든다. 만든 스레드에서만 쓴다.
    /// </summary>
    private sealed class Encoder : IDisposable
    {
        /// <summary>
        /// 장면 하나의 시간(100ns). 화면이 바뀔 때만 넣지만 시각은 30fps 처럼 고르게 매긴다.
        /// 실제 간격을 주면 오래 멈췄다 온 장면에 비트를 몰아 줘 프레임이 커진다.
        /// </summary>
        private const long FrameTime = 10_000_000 / 30;
        private readonly IMFTransform transform;
        /// <summary>인코더가 프레임을 써 넣을 샘플. 다 읽은 뒤에 다시 쓴다.</summary>
        private readonly IMFSample output;
        private readonly IMFMediaBuffer buffer;
        /// <summary>앞 키 프레임의 SPS, PPS. 키 프레임에 빠져 있으면 이것을 붙인다.</summary>
        private (byte[] Sps, byte[] Pps)? sets;
        private long time;

        public Encoder(int width, int height, int bitRate)
        {
            transform = (IMFTransform)Activator.CreateInstance(Type.GetTypeFromCLSID(CLSID_CMSH264EncoderMFT, throwOnError: true)!)!;
            try
            {
                Set(CODECAPI_AVEncCommonRateControlMode, RateControlCbr);
                Set(CODECAPI_AVEncCommonMeanBitRate, (uint)bitRate);
                Set(CODECAPI_AVLowLatencyMode, true);
                Set(CODECAPI_AVEncMPVDefaultBPictureCount, 0u);
                // 연결이 이어지는 동안에는 키 프레임이 따로 필요 없다. 덱이 새로 요청하면 처음부터 다시 만든다.
                Set(CODECAPI_AVEncMPVGOPSize, 3600u);
                var h264 = VideoType(MFVideoFormat_H264, width, height, 30);
                try
                {
                    ((IMFAttributes)h264).SetUINT32(MF_MT_AVG_BITRATE, (uint)bitRate);
                    ((IMFAttributes)h264).SetUINT32(MF_MT_MPEG2_PROFILE, H264ProfileHigh);
                    transform.SetOutputType(0, h264, 0);
                }
                finally
                {
                    Marshal.ReleaseComObject(h264);
                }
                var nv12 = VideoType(MFVideoFormat_NV12, width, height, 30);
                try
                {
                    ((IMFAttributes)nv12).SetUINT32(MF_MT_DEFAULT_STRIDE, (uint)width);
                    transform.SetInputType(0, nv12, 0);
                }
                finally
                {
                    Marshal.ReleaseComObject(nv12);
                }
                transform.ProcessMessage(NotifyBeginStreaming, IntPtr.Zero);
                transform.ProcessMessage(NotifyStartOfStream, IntPtr.Zero);
                // 이 인코더는 샘플을 스스로 만들지 않는다. 크기는 인코더가 알려 준 만큼이다.
                transform.GetOutputStreamInfo(0, out var info);
                MFCreateMemoryBuffer(info.Size, out buffer);
                MFCreateSample(out output);
                output.AddBuffer(buffer);
            }
            catch
            {
                Marshal.ReleaseComObject(transform);
                throw;
            }
        }

        /// <summary>다음 장면부터 쓸 평균 비트레이트</summary>
        public void SetBitRate(int bitRate) => Set(CODECAPI_AVEncCommonMeanBitRate, (uint)bitRate);

        /// <summary>NV12 장면 하나를 압축해 규격의 Annex B 로 돌려준다. 인코더가 아무것도 내지 않으면 null</summary>
        public (byte[] Data, bool Key)? Encode(byte[] nv12, bool key)
        {
            if (key) Set(CODECAPI_AVEncVideoForceKeyFrame, 1u);
            var input = Sample(nv12, time);
            try
            {
                input.SetSampleDuration(FrameTime);
                transform.ProcessInput(0, input, 0);
            }
            finally
            {
                Marshal.ReleaseComObject(input);
            }
            time += FrameTime;
            using var stream = new MemoryStream();
            while (Output() is { } chunk) stream.Write(chunk);
            return stream.Length == 0 ? null : AnnexB(stream.GetBuffer().AsSpan(0, (int)stream.Length), ref sets);
        }

        /// <summary>나온 것 하나. 더 없으면 null</summary>
        private byte[]? Output()
        {
            buffer.SetCurrentLength(0);
            var data = new MftOutputDataBuffer { Sample = Marshal.GetComInterfaceForObject<IMFSample, IMFSample>(output) };
            int result;
            try
            {
                result = transform.ProcessOutput(0, 1, ref data, out _);
            }
            finally
            {
                Marshal.Release(data.Sample);
                if (data.Events != IntPtr.Zero) Marshal.Release(data.Events);
            }
            if (result == NeedMoreInput) return null;
            Marshal.ThrowExceptionForHR(result);
            buffer.Lock(out var at, out _, out var length);
            try
            {
                var bytes = new byte[length];
                Marshal.Copy(at, bytes, 0, (int)length);
                return bytes;
            }
            finally
            {
                buffer.Unlock();
            }
        }

        /// <summary>인코더 설정 하나. 이 인코더가 모르는 설정이면 무시된다.</summary>
        private void Set(Guid api, object value) => ((ICodecAPI)transform).SetValue(api, ref value);

        public void Dispose()
        {
            Marshal.ReleaseComObject(output);
            Marshal.ReleaseComObject(buffer);
            Marshal.ReleaseComObject(transform);
        }
    }
}
