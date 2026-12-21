using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using NFA.Api.Authentication;
using NFA.Api.Logging;
using NFA.Api.Models;
using NFA.Api.Services;
using Xunit;

namespace NFA.Api.Tests;

public class SensitiveDataMaskerTests
{
    private readonly SensitiveDataMasker _masker = new(Opt.Of(new AppLoggingOptions()));

    [Fact]
    public void Masks_password_and_tokens_in_nested_json()
    {
        var masked = _masker.Mask("{\"username\":\"santosh\",\"password\":\"P@ss1\",\"data\":{\"accessToken\":\"eyJ.abc\",\"items\":[{\"refreshToken\":\"r1\"}]}}");
        Assert.DoesNotContain("P@ss1", masked);
        Assert.DoesNotContain("eyJ.abc", masked);
        Assert.DoesNotContain("r1\"", masked);
        Assert.Contains("santosh", masked);
    }

    [Fact]
    public void Masks_non_json_key_values_and_bearer_tokens()
    {
        var masked = _masker.Mask("password=hunter2&user=a Authorization: Bearer abc.def.ghi");
        Assert.DoesNotContain("hunter2", masked);
        Assert.DoesNotContain("abc.def.ghi", masked);
    }

    [Fact]
    public void Truncates_long_payloads()
    {
        var masker = new SensitiveDataMasker(Opt.Of(new AppLoggingOptions { MaxPayloadChars = 50 }));
        Assert.True(masker.Mask("{\"text\":\"" + new string('x', 500) + "\"}").Length < 80);
    }
}

public class HtmlSanitizerTests
{
    [Fact]
    public void Removes_scripts_event_handlers_and_javascript_urls()
    {
        var clean = HtmlSanitizer.Sanitize("<p onclick=\"steal()\">Hi <b>there</b></p><script>alert(1)</script><a href=\"javascript:alert(2)\">x</a><iframe src=\"//evil\"></iframe>");
        Assert.DoesNotContain("<script", clean);
        Assert.DoesNotContain("onclick", clean);
        Assert.DoesNotContain("javascript:", clean);
        Assert.DoesNotContain("<iframe", clean);
        Assert.Contains("<b>there</b>", clean);
    }
}

public class LdapEscapeTests
{
    [Fact]
    public void Escapes_filter_metacharacters()
    {
        Assert.Equal(@"a\2a\28\29\5cb", LdapAuthenticator.Escape(@"a*()\b"));
    }
}

public class AttachmentSignatureTests
{
    [Fact]
    public void Accepts_matching_signatures()
    {
        Assert.True(AttachmentService.SignatureMatches("pdf", Encoding.ASCII.GetBytes("%PDF-1.7 ...")));
        Assert.True(AttachmentService.SignatureMatches("docx", new byte[] { 0x50, 0x4B, 0x03, 0x04, 0, 0 }));
        Assert.True(AttachmentService.SignatureMatches("jpg", new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }));
    }

    [Fact]
    public void Rejects_renamed_executable()
    {
        Assert.False(AttachmentService.SignatureMatches("pdf", new byte[] { 0x4D, 0x5A, 0x90, 0x00 }));
        Assert.False(AttachmentService.SignatureMatches("exe", new byte[] { 0x4D, 0x5A }));
    }
}

public class JwtKeyTests
{
    [Theory]
    [InlineData("")]
    [InlineData("short-key")]
    [InlineData("__SET_VIA_ENV_OR_USER_SECRETS_MIN_32_CHARS__")]
    public void Rejects_missing_or_placeholder_signing_keys(string key)
    {
        Assert.Throws<InvalidOperationException>(() => JwtTokenService.GetKey(new JwtOptions { SigningKey = key }));
    }
}

public class MiddlewareTests
{
    [Fact]
    public async Task Correlation_id_is_echoed_when_safe_and_replaced_when_unsafe()
    {
        var mw = new CorrelationIdMiddleware(_ => Task.CompletedTask, NullLogger<CorrelationIdMiddleware>.Instance);
        var ok = new DefaultHttpContext();
        ok.Request.Headers[CorrelationIdMiddleware.HeaderName] = "abc-12345678";
        await mw.InvokeAsync(ok);
        Assert.Equal("abc-12345678", CorrelationIdMiddleware.Get(ok));

        var bad = new DefaultHttpContext();
        bad.Request.Headers[CorrelationIdMiddleware.HeaderName] = "<script>";
        await mw.InvokeAsync(bad);
        Assert.NotEqual("<script>", CorrelationIdMiddleware.Get(bad));
        Assert.True(Guid.TryParse(CorrelationIdMiddleware.Get(bad), out _));
    }

    [Fact]
    public async Task Business_rule_exception_becomes_422_envelope()
    {
        var ctx = new DefaultHttpContext();
        ctx.Response.Body = new MemoryStream();
        var mw = new GlobalExceptionMiddleware(_ => throw new BusinessRuleException("Release strategy not found."), NullLogger<GlobalExceptionMiddleware>.Instance, new CapturingLogQueue());
        await mw.InvokeAsync(ctx);
        Assert.Equal(422, ctx.Response.StatusCode);
        ctx.Response.Body.Position = 0;
        var body = await new StreamReader(ctx.Response.Body).ReadToEndAsync();
        Assert.Contains("\"success\":false", body);
        Assert.Contains("\"statusCode\":422", body);
        Assert.Contains("Release strategy not found.", body);
    }

    [Fact]
    public async Task Unexpected_exception_returns_500_without_internal_details_and_is_logged()
    {
        var ctx = new DefaultHttpContext();
        ctx.Response.Body = new MemoryStream();
        var queue = new CapturingLogQueue();
        var mw = new GlobalExceptionMiddleware(_ => throw new InvalidOperationException("Server=prod;Password=secret"), NullLogger<GlobalExceptionMiddleware>.Instance, queue);
        await mw.InvokeAsync(ctx);
        Assert.Equal(500, ctx.Response.StatusCode);
        ctx.Response.Body.Position = 0;
        var body = await new StreamReader(ctx.Response.Body).ReadToEndAsync();
        Assert.DoesNotContain("Password", body);
        Assert.Single(queue.Entries);
        Assert.Equal("Error", queue.Entries[0].LogType);
    }
}

public class EnvelopeTests
{
    [Fact]
    public void Ok_and_fail_envelopes_carry_status_and_correlation()
    {
        var ok = ApiResponse<int>.Ok(5, "done", 201, "cid");
        Assert.True(ok.Success);
        Assert.Equal(201, ok.StatusCode);
        var fail = ApiResponse<object>.Fail(409, "conflict", null, "cid");
        Assert.False(fail.Success);
        Assert.Equal(409, fail.StatusCode);
        Assert.Equal("cid", fail.CorrelationId);
    }
}
