using System.Reflection;
using robeem.Contracts.Attendance;
using Xunit;

namespace robeem.Tests.Attendance;

public class DeviceInputOptionalFieldsTests
{
    // MVC treats a property of a non-nullable reference type as [Required] unless the suppression flag is set, so a blank box
    // on the device form fails with "The Model field is required". An optional text field must be declared nullable.
    [Theory]
    [InlineData(nameof(DeviceInput.Model))]
    [InlineData(nameof(DeviceInput.SoftwareVersion))]
    [InlineData(nameof(DeviceInput.SdkVersion))]
    [InlineData(nameof(DeviceInput.Host))]
    public void AnOptionalDeviceField_IsNullable_SoMvcDoesNotRequireIt(string property)
    {
        var info = new NullabilityInfoContext().Create(typeof(DeviceInput).GetProperty(property)!);

        Assert.Equal(NullabilityState.Nullable, info.WriteState);
    }
}
