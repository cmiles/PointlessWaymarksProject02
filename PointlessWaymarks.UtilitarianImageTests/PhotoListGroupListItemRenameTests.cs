using PointlessWaymarks.PhotoMetadataBasicsGui.Controls;

namespace PointlessWaymarks.UtilitarianImageTests;

public class PhotoListGroupListItemRenameTests
{
    [TestCase("greycard.photo.jpg")]
    [TestCase(".greycard.photo.jpg")]
    [TestCase("photo.greycard.jpg")]
    [TestCase("photo.greycard..jpg")]
    public void GetRenameFileNameParts_GreycardWithOptionalDots_IsIgnoredInGroupKey(string fileName)
    {
        var result = PhotoListGroupListItem.GetRenameFileNameParts(fileName);

        Assert.That(result.GroupKey, Is.EqualTo("photo"));
        Assert.That(result.IsGreycard, Is.True);
    }

    [Test]
    public void BuildRenameTargetFileNames_GreycardAndSidecarVariants_ShareBaseName()
    {
        var files = new[]
        {
            "photo.jpg",
            "photo.greycard.jpg",
            "photo.jpg.gcd",
            "photo.greycard.jpg.gcd",
            "photo.greycard.tif",
            "greycard.photo.png"
        }.Select(Path.GetFullPath).ToList();

        var result = PhotoListGroupListItem.BuildRenameTargetFileNames(files, files[0], "renamed");

        Assert.That(result.Collisions, Is.Empty);
        Assert.That(result.TargetNamesBySourcePath[files[0]], Is.EqualTo("renamed.jpg"));
        Assert.That(result.TargetNamesBySourcePath[files[1]], Is.EqualTo("renamed.greycard.jpg"));
        Assert.That(result.TargetNamesBySourcePath[files[2]], Is.EqualTo("renamed.jpg.gcd"));
        Assert.That(result.TargetNamesBySourcePath[files[3]], Is.EqualTo("renamed.greycard.jpg.gcd"));
        Assert.That(result.TargetNamesBySourcePath[files[4]], Is.EqualTo("renamed.tif"));
        Assert.That(result.TargetNamesBySourcePath[files[5]], Is.EqualTo("renamed.png"));
    }

    [Test]
    public void BuildRenameTargetFileNames_GreycardImageWithoutTitleMarker_DropsGreycardAndKeepsSidecarNames()
    {
        var files = new[]
        {
            "_B11109587955.dng",
            "_B11109587955.dng.gcd",
            "_B11109587955.greycard.jpg",
            "_B11109587955.greycard.jpg.gcd"
        }.Select(Path.GetFullPath).ToList();

        var result = PhotoListGroupListItem.BuildRenameTargetFileNames(files, files[2],
            "2026-November-Wild-Dwarf-Morning-Glory");

        Assert.That(result.Collisions, Is.Empty);
        Assert.That(result.TargetNamesBySourcePath[files[0]],
            Is.EqualTo("2026-November-Wild-Dwarf-Morning-Glory.dng"));
        Assert.That(result.TargetNamesBySourcePath[files[1]],
            Is.EqualTo("2026-November-Wild-Dwarf-Morning-Glory.dng.gcd"));
        Assert.That(result.TargetNamesBySourcePath[files[2]],
            Is.EqualTo("2026-November-Wild-Dwarf-Morning-Glory.jpg"));
        Assert.That(result.TargetNamesBySourcePath[files[3]],
            Is.EqualTo("2026-November-Wild-Dwarf-Morning-Glory.jpg.gcd"));
    }

    [Test]
    public void BuildRenameTargetFileNames_GreycardImage_TitleContainsGreycard_KeepsGreycard()
    {
        var file = Path.GetFullPath("photo.greycard.jpg");

        var result = PhotoListGroupListItem.BuildRenameTargetFileNames([file], file, "renamed-greycard");

        Assert.That(result.TargetNamesBySourcePath[file], Is.EqualTo("renamed-greycard.greycard.jpg"));
    }

    [Test]
    public void BuildRenameTargetFileNames_AlreadySluggedGreycardImage_DropsGreycard()
    {
        var file = Path.GetFullPath("2026-November-Wild-Dwarf-Morning-Glory.greycard.jpg");

        var result = PhotoListGroupListItem.BuildRenameTargetFileNames([file], file,
            "2026-November-Wild-Dwarf-Morning-Glory");

        Assert.That(result.TargetNamesBySourcePath[file],
            Is.EqualTo("2026-November-Wild-Dwarf-Morning-Glory.jpg"));
    }

    [TestCase("photo.greycard.xyz", "renamed.greycard.xyz")]
    [TestCase("photo.greycard.jpgfoo", "renamed.greycard.jpgfoo")]
    public void BuildRenameTargetFileNames_GreycardUnknownExtension_KeepsGreycard(
        string fileName, string expectedTarget)
    {
        var file = Path.GetFullPath(fileName);

        var result = PhotoListGroupListItem.BuildRenameTargetFileNames([file], file, "renamed");

        Assert.That(result.TargetNamesBySourcePath[file], Is.EqualTo(expectedTarget));
    }

    [Test]
    public void BuildRenameTargetFileNames_SameBasenameDifferentExtensions_UsesSameNewBase()
    {
        var files = new[] { "photo.jpg", "photo.orf", "photo.jpg.gcd" }
            .Select(Path.GetFullPath).ToList();

        var result = PhotoListGroupListItem.BuildRenameTargetFileNames(files, files[0], "renamed");

        Assert.That(result.TargetNamesBySourcePath[files[0]], Is.EqualTo("renamed.jpg"));
        Assert.That(result.TargetNamesBySourcePath[files[1]], Is.EqualTo("renamed.orf"));
        Assert.That(result.TargetNamesBySourcePath[files[2]], Is.EqualTo("renamed.jpg.gcd"));
    }

    [Test]
    public void BuildRenameTargetFileNames_OtherGroups_AreNumberedInKeyOrder()
    {
        var files = new[] { "zeta.jpg", "alpha.png", "middle.tif" }
            .Select(Path.GetFullPath).ToList();

        var result = PhotoListGroupListItem.BuildRenameTargetFileNames(files, files[0], "renamed");

        Assert.That(result.TargetNamesBySourcePath[files[0]], Is.EqualTo("renamed.jpg"));
        Assert.That(result.TargetNamesBySourcePath[files[1]], Is.EqualTo("renamed-01.png"));
        Assert.That(result.TargetNamesBySourcePath[files[2]], Is.EqualTo("renamed-02.tif"));
    }

    [Test]
    public void BuildRenameTargetFileNames_DxoSuffix_IsDroppedUnlessNeededToAvoidCollision()
    {
        var oneDxoFile = Path.GetFullPath("photo-DxO_DeepPRIME.jpg");
        var dropped = PhotoListGroupListItem.BuildRenameTargetFileNames([oneDxoFile], oneDxoFile, "renamed");
        Assert.That(dropped.TargetNamesBySourcePath[oneDxoFile], Is.EqualTo("renamed.jpg"));

        var baseFile = Path.GetFullPath("photo.jpg");
        var collidingDxoFile = Path.GetFullPath("photo-DxO_DeepPRIME.jpg");
        var kept = PhotoListGroupListItem.BuildRenameTargetFileNames(
            [baseFile, collidingDxoFile], baseFile, "renamed");

        Assert.That(kept.Collisions, Is.Empty);
        Assert.That(kept.TargetNamesBySourcePath[baseFile], Is.EqualTo("renamed.jpg"));
        Assert.That(kept.TargetNamesBySourcePath[collidingDxoFile], Is.EqualTo("renamed-DxO_DeepPRIME.jpg"));
    }

    [Test]
    public void BuildRenameTargetFileNames_UnresolvableDuplicateTargets_ReportsCollision()
    {
        var first = Path.GetFullPath(Path.Combine("folder-one", "photo.jpg"));
        var second = Path.GetFullPath(Path.Combine("folder-two", "photo.jpg"));

        var result = PhotoListGroupListItem.BuildRenameTargetFileNames([first, second], first, "renamed");

        Assert.That(result.Collisions, Is.Not.Empty);
    }

    [Test]
    public void BuildRenameTargetFileNames_GreycardSidecar_KeepsFullParentFileName()
    {
        var files = new[] { "_B271189.dng", "_B271189.dng.gcd", "_B271189.jpg", "_B271189.jpg.gcd" }
            .Select(Path.GetFullPath).ToList();

        var result = PhotoListGroupListItem.BuildRenameTargetFileNames(files, files[0], "renamed");

        Assert.That(result.Collisions, Is.Empty);
        Assert.That(result.TargetNamesBySourcePath[files[0]], Is.EqualTo("renamed.dng"));
        Assert.That(result.TargetNamesBySourcePath[files[1]], Is.EqualTo("renamed.dng.gcd"));
        Assert.That(result.TargetNamesBySourcePath[files[2]], Is.EqualTo("renamed.jpg"));
        Assert.That(result.TargetNamesBySourcePath[files[3]], Is.EqualTo("renamed.jpg.gcd"));
    }

    [Test]
    public void BuildRenameTargetFileNames_GreycardSidecarForUnknownExtension_StaysWithParent()
    {
        var files = new[] { "photo.jpg", "photo.xyz", "photo.xyz.gcd" }
            .Select(Path.GetFullPath).ToList();

        var result = PhotoListGroupListItem.BuildRenameTargetFileNames(files, files[0], "renamed");

        Assert.That(result.TargetNamesBySourcePath[files[1]], Is.EqualTo("renamed.xyz"));
        Assert.That(result.TargetNamesBySourcePath[files[2]], Is.EqualTo("renamed.xyz.gcd"));
    }

    [Test]
    public void BuildRenameTargetFileNames_GreycardSidecar_FollowsParentDxoSuffix()
    {
        var files = new[] { "photo.jpg", "photo-DxO_DeepPRIME.jpg", "photo-DxO_DeepPRIME.jpg.gcd" }
            .Select(Path.GetFullPath).ToList();

        var result = PhotoListGroupListItem.BuildRenameTargetFileNames(files, files[0], "renamed");

        Assert.That(result.Collisions, Is.Empty);
        Assert.That(result.TargetNamesBySourcePath[files[1]], Is.EqualTo("renamed-DxO_DeepPRIME.jpg"));
        Assert.That(result.TargetNamesBySourcePath[files[2]], Is.EqualTo("renamed-DxO_DeepPRIME.jpg.gcd"));
    }

    [Test]
    public void FindUnlistedGreycardSidecars_FindsOnlySidecarsNotAlreadyListed()
    {
        var directory = Directory.CreateTempSubdirectory("pw-rename-test-");
        try
        {
            var dng = Path.Combine(directory.FullName, "_B271189.dng");
            var dngSidecar = dng + ".gcd";
            var jpg = Path.Combine(directory.FullName, "_B271189.jpg");
            var jpgSidecar = jpg + ".gcd";
            foreach (var file in new[] { dng, dngSidecar, jpg, jpgSidecar }) File.WriteAllText(file, string.Empty);

            var result = PhotoListGroupListItem.FindUnlistedGreycardSidecars([dng, jpg, jpgSidecar]);

            Assert.That(result, Is.EqualTo(new[] { dngSidecar }));
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Test]
    public void BuildRenameTargetFileNames_DottedBasename_IsNotMisstripped()
    {
        var files = new[] { "capture.with.dots.jpg", "capture.with.dots.xmp", "capture.with.dots.tif" }
            .Select(Path.GetFullPath).ToList();

        var result = PhotoListGroupListItem.BuildRenameTargetFileNames(files, files[0], "renamed");

        Assert.That(result.TargetNamesBySourcePath[files[0]], Is.EqualTo("renamed.jpg"));
        Assert.That(result.TargetNamesBySourcePath[files[1]], Is.EqualTo("renamed.xmp"));
        Assert.That(result.TargetNamesBySourcePath[files[2]], Is.EqualTo("renamed.tif"));
    }
}