using TutoriaApi.Core.Constants;
using TutoriaApi.Core.Exceptions;
using Xunit;
using static TutoriaApi.Tests.Unit.Tenancy.TenantTestSupport;

namespace TutoriaApi.Tests.Unit.Tenancy;

public class TenantContextTests
{
    [Fact]
    public void UniversityId_SignedInStaff_ComesFromTheToken()
    {
        var tenant = Staff(universityId: 9);

        Assert.Equal(9, tenant.UniversityId);
        Assert.True(tenant.IsResolved);
        Assert.False(tenant.IsElevated);
    }

    [Fact]
    public void UniversityId_NoSignedInUser_IsUnresolved()
    {
        var tenant = BackgroundJob();

        Assert.Null(tenant.UniversityId);
        Assert.False(tenant.IsResolved);
        Assert.False(tenant.IsElevated);
    }

    [Fact]
    public void UniversityId_SuperAdmin_IsNotElevatedAutomatically()
    {
        var tenant = SuperAdmin();

        Assert.Null(tenant.UniversityId);
        Assert.False(tenant.IsElevated);
        Assert.False(tenant.IsResolved);
    }

    [Fact]
    public void Use_BackgroundJob_SetsTheInstitutionUntilDisposed()
    {
        var tenant = BackgroundJob();

        using (tenant.Use(4))
        {
            Assert.Equal(4, tenant.UniversityId);
            Assert.True(tenant.IsResolved);
        }

        Assert.Null(tenant.UniversityId);
    }

    [Fact]
    public void Use_SuperAdmin_MayActForAnyInstitution()
    {
        var tenant = SuperAdmin();

        using (tenant.Use(12))
            Assert.Equal(12, tenant.UniversityId);
    }

    [Fact]
    public void Use_StaffOwnInstitution_IsAllowed()
    {
        var tenant = Staff(universityId: 9);

        using (tenant.Use(9))
            Assert.Equal(9, tenant.UniversityId);
    }

    [Theory]
    [InlineData(UserTypes.Manager)]
    [InlineData(UserTypes.Professor)]
    [InlineData(UserTypes.Tutor)]
    [InlineData(UserTypes.PlatformCoordinator)]
    [InlineData(UserTypes.Student)]
    public void Use_StaffOfAnotherInstitution_IsRefused(string userType)
    {
        var tenant = Staff(universityId: 9, userType);

        Assert.Throws<TenantViolationException>(() => tenant.Use(10));
        Assert.Equal(9, tenant.UniversityId);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public void Use_InvalidInstitution_Throws(int universityId)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => BackgroundJob().Use(universityId));
    }

    [Fact]
    public void Elevate_SuperAdmin_TurnsFilteringOffUntilDisposed()
    {
        var tenant = SuperAdmin();

        using (tenant.Elevate("platform report"))
        {
            Assert.True(tenant.IsElevated);
            Assert.True(tenant.IsResolved);
            Assert.Null(tenant.UniversityId);
        }

        Assert.False(tenant.IsElevated);
    }

    [Fact]
    public void Elevate_BackgroundJob_IsAllowed()
    {
        var tenant = BackgroundJob();

        using (tenant.Elevate("nightly retention job"))
            Assert.True(tenant.IsElevated);
    }

    [Theory]
    [InlineData(UserTypes.Manager)]
    [InlineData(UserTypes.Professor)]
    [InlineData(UserTypes.Student)]
    public void Elevate_InstitutionStaff_IsRefused(string userType)
    {
        var tenant = Staff(universityId: 9, userType);

        Assert.Throws<TenantViolationException>(() => tenant.Elevate("curiosity"));
        Assert.False(tenant.IsElevated);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Elevate_WithoutReason_Throws(string reason)
    {
        Assert.Throws<ArgumentException>(() => SuperAdmin().Elevate(reason));
    }

    [Fact]
    public void Scopes_Nest_AndUnwindInOrder()
    {
        var tenant = BackgroundJob();

        using (tenant.Use(1))
        {
            using (tenant.Elevate("cross-institution step"))
            {
                Assert.True(tenant.IsElevated);
                Assert.Null(tenant.UniversityId);
            }

            Assert.False(tenant.IsElevated);
            Assert.Equal(1, tenant.UniversityId);
        }

        Assert.False(tenant.IsResolved);
    }

    [Fact]
    public void Scope_DisposedTwice_PopsOnlyOnce()
    {
        var tenant = BackgroundJob();
        var outer = tenant.Use(1);
        var inner = tenant.Use(2);

        inner.Dispose();
        inner.Dispose();

        Assert.Equal(1, tenant.UniversityId);
        outer.Dispose();
        Assert.Null(tenant.UniversityId);
    }
}
