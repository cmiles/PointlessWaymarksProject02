using PointlessWaymarks.PhotoMetadataBasicsGui.Controls;

namespace PointlessWaymarks.UtilitarianImageTests;

public class PhotoListContextNameIncrementTests
{
    [Test]
    public void AddNameIncrement_AddsTwoDigitIncrement()
    {
        var result = PhotoListContext.AddNameIncrement("Trip", 1);

        Assert.That(result, Is.EqualTo("Trip 01"));
    }

    [Test]
    public void AddNameIncrement_ReplacesExistingIncrement()
    {
        var result = PhotoListContext.AddNameIncrement("Trip 01", 2);

        Assert.That(result, Is.EqualTo("Trip 02"));
    }

    [TestCase("Trip 01", "Trip")]
    [TestCase("Trip 123", "Trip")]
    public void RemoveNameIncrement_RemovesTrailingIncrement(string title, string expected)
    {
        var result = PhotoListContext.RemoveNameIncrement(title);

        Assert.That(result, Is.EqualTo(expected));
    }

    [TestCase("Trip", "Trip")]
    [TestCase("Trip 2024", "Trip 2024")]
    public void RemoveNameIncrement_LeavesTitleWithoutTwoOrThreeDigitIncrement(string title, string expected)
    {
        var result = PhotoListContext.RemoveNameIncrement(title);

        Assert.That(result, Is.EqualTo(expected));
    }
}