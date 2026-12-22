using Microsoft.Extensions.Logging;
using Soenneker.Validators.Email.Disposable.Abstract;
using System.Threading.Tasks;
using Soenneker.Utils.AsyncSingleton;
using Soenneker.Utils.File.Abstract;
using Soenneker.Utils.Paths.Resources.Abstract;
using System;
using System.Threading;
using Soenneker.Utils.String.Abstract;
using Soenneker.Extensions.ValueTask;
using Soenneker.Extensions.String;

namespace Soenneker.Validators.Email.Disposable;

public sealed class EmailDisposableValidator : Validator.Validator, IEmailDisposableValidator
{
    private static readonly Action<ILogger, string, Exception?> _logDomain =
        LoggerMessage.Define<string>(LogLevel.Warning, default, "Domain ({domain}) detected as disposable", new LogDefineOptions { SkipEnabledCheck = true });

    private static readonly Action<ILogger, string, Exception?> _logEmail =
        LoggerMessage.Define<string>(LogLevel.Warning, default, "Email ({email}) detected as disposable", new LogDefineOptions { SkipEnabledCheck = true });

    private readonly IStringUtil _stringUtil;
    private readonly AsyncSingleton<DisposableDomainIndex> _domains;
    private readonly IFileUtil _fileUtil;
    private readonly IResourcesPathUtil _resourcesPathUtil;

    public EmailDisposableValidator(IFileUtil fileUtil, IResourcesPathUtil resourcesPathUtil, IStringUtil stringUtil, ILogger<EmailDisposableValidator> logger) : base(logger)
    {
        _fileUtil = fileUtil;
        _resourcesPathUtil = resourcesPathUtil;
        _stringUtil = stringUtil;

        _domains = new AsyncSingleton<DisposableDomainIndex>(this,
            static (state, token) => ((EmailDisposableValidator)state).CreateIndex(token));
    }

    private async ValueTask<DisposableDomainIndex> CreateIndex(CancellationToken token)
    {
        string path = await _resourcesPathUtil.GetResourceFilePath("data-email-disposables.txt", token).NoSync();

        return await DisposableDomainIndex.Load(_fileUtil, path, token).NoSync();
    }

    public async ValueTask<bool> Validate(string? email, bool log = false, CancellationToken cancellationToken = default)
    {
        if (email.IsNullOrWhiteSpace())
        {
            Logger.LogWarning("Email is null or whitespace, failing");
            return false;
        }

        ReadOnlyMemory<char> domain;
        if (_stringUtil is Soenneker.Utils.String.StringUtil)
        {
            int at = email.LastIndexOf('@');
            domain = at > 0 ? email.AsMemory(at + 1) : default;
        }
        else
        {
            domain = _stringUtil.GetDomainFromEmail(email).AsMemory();
        }

        if (domain.Span.IsWhiteSpace())
        {
            Logger.LogWarning("Domain is null or whitespace, failing");
            return false;
        }

        DisposableDomainIndex domains = await _domains.Get(cancellationToken).NoSync();
        if (domains.Contains(domain.Span))
        {
            if (log && Logger.IsEnabled(LogLevel.Warning))
                _logEmail(Logger, email, null);

            return false;
        }

        return true;
    }

    public async ValueTask<bool> ValidateDomain(string? domain, bool log = false, CancellationToken cancellationToken = default)
    {
        if (domain.IsNullOrWhiteSpace())
        {
            Logger.LogWarning("Domain is null or whitespace, failing");
            return false;
        }

        if ((await _domains.Get(cancellationToken)
                .NoSync()).Contains(domain))
        {
            if (log && Logger.IsEnabled(LogLevel.Warning))
                _logDomain(Logger, domain, null);

            return false;
        }

        return true;
    }

    /// <summary>
    /// Asynchronously releases resources used by the current instance.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    public ValueTask DisposeAsync()
    {
        return _domains.DisposeAsync();
    }

    /// <summary>
    /// Releases resources used by the current instance.
    /// </summary>
    public void Dispose()
    {
        _domains.Dispose();
    }
}
