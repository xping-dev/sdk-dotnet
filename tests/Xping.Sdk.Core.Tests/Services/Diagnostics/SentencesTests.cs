/*
 * © 2026 Xping.io. All Rights Reserved.
 * License: [MIT]
 */

using Xping.Sdk.Core.Services.Diagnostics;

namespace Xping.Sdk.Core.Tests.Services.Diagnostics;

public sealed class SentencesTests
{
    [Theory]
    [InlineData("LogLevel has an undefined value (42).", "LogLevel has an undefined value (42).")]
    [InlineData("host failed to build", "host failed to build.")]
    [InlineData("  padded  ", "padded.")]
    [InlineData("Really?", "Really?")]
    [InlineData("Stop!", "Stop!")]
    [InlineData("Could not load 'appsettings.json.'", "Could not load 'appsettings.json.'")]
    [InlineData("It said (see above.)", "It said (see above.)")]
    [InlineData("Waiting\u2026", "Waiting\u2026")]
    [InlineData("Could not load 'appsettings.json'", "Could not load 'appsettings.json'.")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void End_AddsAPeriodOnlyWhenTheTextHasNoEnding(string? text, string expected) =>
        Assert.Equal(expected, Sentences.End(text));

    [Fact]
    public void Join_EndsEachMessageOnceAndSkipsBlankOnes() =>
        Assert.Equal(
            "LogLevel has an undefined value (42). LocalStorePath is not a valid path.",
            Sentences.Join(["LogLevel has an undefined value (42).", " ", "LocalStorePath is not a valid path"]));
}
