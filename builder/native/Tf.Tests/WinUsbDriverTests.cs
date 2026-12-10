// Windows USB 드라이버(1·1.5세대 libusb-win32, 2세대 WinUSB)의 INF·저장소 확인·카탈로그 서명.
// 실제 설치(CryptCAT, DiInstallDriver)는 Windows 에서만 되므로 빌드 PC 에서 확인했다.
using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Xunit;

namespace Tf.Tests;

public class WinUsbDriverTests
{
    static readonly Asn1Tag Context0 = new(TagClass.ContextSpecific, 0, isConstructed: true);

    [Fact]
    public void MaskRomInfUsesLibusb0()
    {
        var inf = WinUsbDriver.Inf(WinUsbDriver.Rockchip);
        Assert.All(inf, c => Assert.True(c < 0x80));
        Assert.DoesNotContain("\n", inf.Replace("\r\n", ""));
        Assert.Contains(WinUsbDriver.Rockchip.Marker, inf);
        Assert.Contains("[Devices.NTamd64]\r\n%DeviceName% = USB_Install, USB\\VID_2207&PID_330C\r\n", inf);
        Assert.Contains("AddService = libusb0, 0x00000002, Service_Install", inf);
        Assert.Contains("ServiceBinary = %12%\\libusb0.sys", inf);
        Assert.Contains("[Dll_Files]\r\nlibusbk.dll", inf);
        Assert.Contains("CatalogFile = tf-rockchip-maskrom.cat", inf);
        Assert.Contains("\"{0B407E1E-5961-4238-84E8-1D458188614E}\"", inf);
        Assert.DoesNotContain("WINUSB", inf);
    }

    [Fact]
    public void EdlInfUsesInboxWinUsb()
    {
        var inf = WinUsbDriver.Inf(WinUsbDriver.Qualcomm);
        Assert.All(inf, c => Assert.True(c < 0x80));
        Assert.Contains(WinUsbDriver.Qualcomm.Marker, inf);
        Assert.Contains(@"%DeviceName% = USB_Install, USB\VID_05C6&PID_9008", inf);
        Assert.Contains("Needs   = WINUSB.NT\r\n", inf);
        Assert.Contains("CatalogFile = tf-qualcomm-edl.cat", inf);
        Assert.DoesNotContain("libusb0", inf);
    }

    [Fact]
    public void StagedLooksForMarkerInOemInf()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            Assert.False(WinUsbDriver.Staged(WinUsbDriver.Rockchip, Path.Combine(dir, "none")));
            File.WriteAllText(Path.Combine(dir, "oem3.inf"), "; other driver\r\n");
            File.WriteAllText(Path.Combine(dir, "tf.inf"), WinUsbDriver.Inf(WinUsbDriver.Rockchip));
            Assert.False(WinUsbDriver.Staged(WinUsbDriver.Rockchip, dir));
            File.WriteAllText(Path.Combine(dir, "oem7.inf"), WinUsbDriver.Inf(WinUsbDriver.Rockchip));
            Assert.True(WinUsbDriver.Staged(WinUsbDriver.Rockchip, dir));
            Assert.False(WinUsbDriver.Staged(WinUsbDriver.Qualcomm, dir));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void SignHashesCtlContentsAndSignsAttributes()
    {
        // 서명 전 카탈로그 모양: ContentInfo(signedData, [0] SignedData(1, {}, ContentInfo(CTL, [0] SEQUENCE)))
        var w = new AsnWriter(AsnEncodingRules.DER);
        w.PushSequence();
        w.WriteObjectIdentifier("1.2.840.113549.1.7.2");
        w.PushSequence(Context0);
        w.PushSequence();
        w.WriteInteger(1);
        w.PushSetOf();
        w.PopSetOf();
        w.PushSequence();
        w.WriteObjectIdentifier("1.3.6.1.4.1.311.10.1");
        w.PushSequence(Context0);
        w.PushSequence();
        w.WriteOctetString([1, 2, 3]);
        w.PopSequence();
        w.PopSequence(Context0);
        w.PopSequence();
        w.PopSequence();
        w.PopSequence(Context0);
        w.PopSequence();
        using var key = RSA.Create(2048);
        using var cert = new CertificateRequest("CN=test", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            .CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));

        var signed = WinUsbDriver.Sign(w.Encode(), cert, key);

        var outer = new AsnReader(signed, AsnEncodingRules.DER).ReadSequence();
        outer.ReadObjectIdentifier();
        var data = outer.ReadSequence(Context0).ReadSequence();
        data.ReadInteger();
        data.ReadSetOf();
        data.ReadSequence();
        Assert.Equal(cert.RawData, data.ReadSetOf(Context0).ReadEncodedValue().ToArray());
        var signer = data.ReadSetOf().ReadSequence();
        signer.ReadInteger();
        signer.ReadSequence();
        signer.ReadSequence();
        var attributes = signer.ReadEncodedValue().ToArray();
        signer.ReadSequence();
        var signature = signer.ReadOctetString();
        // messageDigest 는 CTL 의 태그·길이(30 05)를 뺀 내용의 해시다.
        Assert.True(attributes.AsSpan().IndexOf(SHA256.HashData(new byte[] { 4, 3, 1, 2, 3 })) > 0);
        attributes[0] = 0x31;
        Assert.True(key.VerifyData(attributes, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
    }
}
