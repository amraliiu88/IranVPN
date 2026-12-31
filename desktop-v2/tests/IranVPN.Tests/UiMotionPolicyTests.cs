using IranVPN.Core.Domain;
using Xunit;
namespace IranVPN.Tests;
public sealed class UiMotionPolicyTests
{
    [Theory]
    [InlineData(false,false,true,true)]
    [InlineData(true,false,true,false)]
    [InlineData(false,true,true,false)]
    [InlineData(false,false,false,false)]
    [InlineData(true,true,false,false)]
    public void HonorsMotionPreferences(bool reduced,bool matte,bool system,bool expected) => Assert.Equal(expected,UiMotionPolicy.Enabled(reduced,matte,system));
    [Fact] public void MotionDurationsAreBrief(){Assert.InRange(UiMotionPolicy.NavigationMs,120,180);Assert.InRange(UiMotionPolicy.StateMs,120,180);}
}
