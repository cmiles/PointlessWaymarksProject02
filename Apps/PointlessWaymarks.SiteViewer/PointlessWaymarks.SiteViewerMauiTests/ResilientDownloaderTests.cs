using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using PointlessWaymarks.SiteViewerMaui.Services;

namespace PointlessWaymarks.SiteViewerMauiTests;

[TestFixture]
public class ResilientDownloaderTests
{
    private string _tempDir = null!;

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "SiteViewer_DownloaderTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_tempDir))
        {
            try { Directory.Delete(_tempDir, true); } catch { }
        }
    }

    [Test]
    public async Task VerifySha1Async_MatchesCorrectHash()
    {
        var testFilePath = Path.Combine(_tempDir, "testfile.bin");
        var content = Encoding.UTF8.GetBytes("The quick brown fox jumps over the lazy dog");
        await File.WriteAllBytesAsync(testFilePath, content);

        using var sha1 = SHA1.Create();
        var expectedHash = BitConverter.ToString(sha1.ComputeHash(content)).Replace("-", "");

        var result = await ResilientDownloader.VerifySha1Async(testFilePath, expectedHash, CancellationToken.None);
        Assert.That(result, Is.True);
    }

    [Test]
    public async Task VerifySha1Async_FailsOnMismatchedHash()
    {
        var testFilePath = Path.Combine(_tempDir, "testfile.bin");
        var content = Encoding.UTF8.GetBytes("Different content");
        await File.WriteAllBytesAsync(testFilePath, content);

        var result = await ResilientDownloader.VerifySha1Async(testFilePath, "0000000000000000000000000000000000000000", CancellationToken.None);
        Assert.That(result, Is.False);
    }

    [Test]
    public async Task VerifySha1Async_ReturnsFalseForNonExistentFile()
    {
        var nonExistent = Path.Combine(_tempDir, "doesnotexist.bin");
        var result = await ResilientDownloader.VerifySha1Async(nonExistent, "0000000000000000000000000000000000000000", CancellationToken.None);
        Assert.That(result, Is.False);
    }
}
