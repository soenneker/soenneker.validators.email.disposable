using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using Soenneker.Validators.Email.Disposable.Abstract;
using Soenneker.Tests.HostedUnit;


namespace Soenneker.Validators.Email.Disposable.Tests;

[ClassDataSource<Host>(Shared = SharedType.PerTestSession)]
public class EmailDisposableValidatorTests : HostedUnitTest
{
    private readonly IEmailDisposableValidator _validator;

    public EmailDisposableValidatorTests(Host host) : base(host)
    {
        _validator = Resolve<IEmailDisposableValidator>(true);
    }

    [Test]
    public async ValueTask Domain_lookup_requires_a_complete_line(CancellationToken cancellationToken)
    {
        (await _validator.ValidateDomain("mailinator.com.extra", cancellationToken: cancellationToken)).Should().BeTrue();
        (await _validator.ValidateDomain("mailinator.com", cancellationToken: cancellationToken)).Should().BeFalse();
    }

    [Test]
    [Arguments("MAILINATOR.COM")]
    [Arguments("mailina\u00adtor.com")]
    [Arguments("mai\0linator.com")]
    public async ValueTask Domain_comparison_preserves_invariant_case_rules(string domain, CancellationToken cancellationToken)
    {
        bool expected = !System.StringComparer.InvariantCultureIgnoreCase.Equals("mailinator.com", domain);
        (await _validator.ValidateDomain(domain, cancellationToken: cancellationToken)).Should().Be(expected);
        (await _validator.Validate("test@" + domain, cancellationToken: cancellationToken)).Should().Be(expected);
    }

    [Test]
    public async ValueTask Should_NotHaveValidationError_When_EmailIsNotDisposable(CancellationToken cancellationToken)
    {
        const string email = "test@gmail.com";

        bool result = await _validator.Validate(email, cancellationToken: cancellationToken);

        result.Should().BeTrue();
    }

    [Test]
    public async ValueTask Should_HaveValidationError_When_EmailIsDisposable(CancellationToken cancellationToken)
    {
        const string email = "test@mailinator.com";

        bool result = await _validator.Validate(email, cancellationToken: cancellationToken);

        result.Should().BeFalse();
    }

    [Test]
    public async ValueTask Domain_lookup_uses_last_separator_and_rejects_missing_parts(CancellationToken cancellationToken)
    {
        foreach (string email in new[] {"@gmail.com", "name@", "name@  ", "missing", "a@b@MAILINATOR.COM"})
            (await _validator.Validate(email, cancellationToken: cancellationToken)).Should().BeFalse();

        (await _validator.Validate("a@b@GMAIL.COM", cancellationToken: cancellationToken)).Should().BeTrue();
    }
}
