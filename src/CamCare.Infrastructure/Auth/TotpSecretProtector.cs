using Microsoft.AspNetCore.DataProtection;
using CamCare.Application.Abstractions;

namespace CamCare.Infrastructure.Auth;

/// <summary>Encrypts authenticator secrets before they reach the database. The keys live outside the database.</summary>
internal sealed class TotpSecretProtector(IDataProtectionProvider provider) : ITotpSecretProtector
{
    private readonly IDataProtector _protector = provider.CreateProtector("CamCare.Totp.v1");

    public string Protect(byte[] secret) => Convert.ToBase64String(_protector.Protect(secret));

    public byte[] Unprotect(string protectedValue) => _protector.Unprotect(Convert.FromBase64String(protectedValue));
}
