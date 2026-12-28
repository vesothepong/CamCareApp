using System.Security.Cryptography;
using CamCare.Application.Abstractions;
using CamCare.Application.Auth;
using CamCare.Application.Common;
using CamCare.Application.Features.Auth;
using CamCare.Application.Features.Providers;
using CamCare.Domain;
using CamCare.Domain.Auth;
using CamCare.Domain.Common;
using CamCare.Domain.Providers;
using CamCare.Infrastructure.Security;

// Checks for sign-in, sessions, second factor and provider verification, using in-memory stand-ins for the data layer.
internal static class AuthChecks
{
    private const string PhoneText = "012 345 678";
    private const string Phone = "+85512345678";

    public static void Run(Action<string, Func<bool>> check)
    {
        // ---------- Phone numbers ----------
        check("phone: 012 345 678 becomes +85512345678", () => Parse("012 345 678") == "+85512345678");
        check("phone: +855 12 345 678 and 85512345678 are accepted", () => Parse("+855 12 345 678") == "+85512345678" && Parse("85512345678") == "+85512345678");
        check("phone: too short, foreign and non-numeric numbers are refused", () => Parse("012 345") is null && Parse("+66 812345678") is null && Parse("call me") is null && Parse("") is null);

        // ---------- One-time codes ----------
        check("otp: a code is stored only as a keyed hash and sent as 6 digits", () =>
        {
            var w = new World();
            var r = w.RequestOtp(PhoneText);
            var code = w.Sender.LastCode!;
            var stored = w.Otps.All.Single();
            return r.IsSuccess && code.Length == 6 && code.All(char.IsAsciiDigit) && stored.CodeHash != code && stored.CodeHash.Length == 64;
        });
        check("otp: an invalid phone number is refused", () => new World().RequestOtp("123").Failure?.Code == "phone.invalid");
        check("otp: a second request within a minute is refused", () =>
        {
            var w = new World();
            w.RequestOtp(PhoneText);
            return w.RequestOtp(PhoneText).Failure?.Kind == ErrorKind.TooManyRequests;
        });
        check("otp: no more than five codes an hour", () =>
        {
            var w = new World();
            for (var i = 0; i < 5; i++)
            {
                if (!w.RequestOtp(PhoneText).IsSuccess) { return false; }
                w.Clock.Advance(TimeSpan.FromSeconds(61));
            }

            return w.RequestOtp(PhoneText).Failure?.Code == "otp.limit";
        });
        check("otp: the answer is the same for a new and an existing phone", () =>
        {
            var w = new World();
            var first = w.RequestOtp(PhoneText);
            w.SignIn(PhoneText);
            w.Clock.Advance(TimeSpan.FromMinutes(2));
            var second = w.RequestOtp(PhoneText);
            return first.IsSuccess && second.IsSuccess && first.Value!.ExpiresInSeconds == second.Value!.ExpiresInSeconds;
        });
        check("otp: the right code creates a customer and starts a session", () =>
        {
            var w = new World();
            var r = w.SignIn(PhoneText, "Sokha");
            var user = w.Users.All.Single();
            return r.IsSuccess && r.Value!.IsNewUser && user.Phone == Phone && user.HasRole(UserRole.Customer) && user.PhoneVerifiedAt is not null
                && user.DisplayName == "Sokha" && r.Value.Tokens.RefreshToken.Length >= 40;
        });
        check("otp: signing in again finds the same account", () =>
        {
            var w = new World();
            var first = w.SignIn(PhoneText);
            w.Clock.Advance(TimeSpan.FromMinutes(2));
            var second = w.SignIn(PhoneText);
            return second.IsSuccess && !second.Value!.IsNewUser && w.Users.All.Count == 1 && first.Value!.Tokens.RefreshToken != second.Value.Tokens.RefreshToken;
        });
        check("otp: a wrong code is refused and the attempt is counted", () =>
        {
            var w = new World();
            w.RequestOtp(PhoneText);
            var r = w.Verify(PhoneText, string.Equals("000000", w.Sender.LastCode, StringComparison.Ordinal) ? "111111" : "000000");
            return r.Failure?.Code == "otp.invalid" && w.Otps.All.Single().Attempts == 1;
        });
        check("otp: after five wrong guesses even the right code is refused", () =>
        {
            var w = new World();
            w.RequestOtp(PhoneText);
            var right = w.Sender.LastCode!;
            var wrong = right == "000000" ? "111111" : "000000";
            for (var i = 0; i < 5; i++) { w.Verify(PhoneText, wrong); }

            return w.Verify(PhoneText, right).Failure?.Code == "otp.invalid" && w.Users.All.Count == 0;
        });
        check("otp: a code works only once", () =>
        {
            var w = new World();
            w.RequestOtp(PhoneText);
            var code = w.Sender.LastCode!;
            return w.Verify(PhoneText, code).IsSuccess && w.Verify(PhoneText, code).Failure?.Code == "otp.invalid";
        });
        check("otp: a code expires after five minutes", () =>
        {
            var w = new World();
            w.RequestOtp(PhoneText);
            var code = w.Sender.LastCode!;
            w.Clock.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1));
            return w.Verify(PhoneText, code).Failure?.Code == "otp.invalid";
        });
        check("otp: letters, short codes and unknown phones are refused the same way", () =>
        {
            var w = new World();
            w.RequestOtp(PhoneText);
            return w.Verify(PhoneText, "12ab56").Failure?.Code == "otp.invalid" && w.Verify(PhoneText, "123").Failure?.Code == "otp.invalid"
                && w.Verify("098 765 432", "123456").Failure?.Code == "otp.invalid";
        });
        check("otp: a suspended account cannot sign in", () =>
        {
            var w = new World();
            w.SignIn(PhoneText);
            w.Users.All.Single().Suspend(w.Clock.UtcNow);
            w.Clock.Advance(TimeSpan.FromMinutes(2));
            return w.SignIn(PhoneText).Failure?.Code == "auth.account_disabled";
        });

        // ---------- Sessions ----------
        check("session: a refresh gives a new pair and revokes the old token", () =>
        {
            var w = new World();
            var first = w.SignIn(PhoneText).Value!.Tokens;
            var next = w.Refresh(first.RefreshToken);
            return next.IsSuccess && next.Value!.RefreshToken != first.RefreshToken && w.Tokens.All.Count(t => t.IsRevoked) == 1 && w.Refresh(next.Value.RefreshToken).IsSuccess;
        });
        check("session: showing a used refresh token revokes the whole family", () =>
        {
            var w = new World();
            var first = w.SignIn(PhoneText).Value!.Tokens;
            var second = w.Refresh(first.RefreshToken).Value!;
            w.Clock.Advance(TimeSpan.FromSeconds(31));
            var replay = w.Refresh(first.RefreshToken);
            return replay.Failure?.Code == "session.reuse_detected" && w.Refresh(second.RefreshToken).Failure is not null
                && w.Audit.Entries.Contains("auth.refresh_reuse_detected");
        });
        check("session: two tabs that renew at the same moment both stay signed in", () =>
        {
            var w = new World();
            var first = w.SignIn(PhoneText).Value!.Tokens;
            var tabA = w.Refresh(first.RefreshToken).Value!;
            w.Clock.Advance(TimeSpan.FromSeconds(20));
            var tabB = w.Refresh(first.RefreshToken);
            return tabB.IsSuccess && w.Refresh(tabA.RefreshToken).IsSuccess && w.Refresh(tabB.Value!.RefreshToken).IsSuccess;
        });
        check("session: after signing out, the token used just before does not bring the session back", () =>
        {
            var w = new World();
            var first = w.SignIn(PhoneText).Value!.Tokens;
            var second = w.Refresh(first.RefreshToken).Value!;
            w.Tokens.RevokeFamilyAsync(w.Tokens.All[0].FamilyId, w.Clock.UtcNow, CancellationToken.None).Wait();
            return w.Refresh(first.RefreshToken).Failure is not null && w.Refresh(second.RefreshToken).Failure is not null;
        });
        check("session: an expired refresh token is refused", () =>
        {
            var w = new World();
            var first = w.SignIn(PhoneText).Value!.Tokens;
            w.Clock.Advance(TimeSpan.FromDays(31));
            return w.Refresh(first.RefreshToken).Failure?.Code == "session.invalid";
        });
        check("session: garbage and unknown refresh tokens are refused", () =>
            new World().Refresh("not-a-token").Failure?.Code == "session.invalid" && new World().Refresh(new string('x', 500)).Failure?.Code == "session.invalid");
        check("session: a suspended user cannot refresh", () =>
        {
            var w = new World();
            var first = w.SignIn(PhoneText).Value!.Tokens;
            w.Users.All.Single().Suspend(w.Clock.UtcNow);
            return w.Refresh(first.RefreshToken).Failure?.Code == "session.invalid";
        });
        check("session: logout ends the session, and an unknown token is ignored", () =>
        {
            var w = new World();
            var first = w.SignIn(PhoneText).Value!.Tokens;
            new LogoutHandler(w.Tokens, w.Hasher, w.Uow, w.Clock).HandleAsync(new LogoutCommand("unknown"), default).GetAwaiter().GetResult();
            new LogoutHandler(w.Tokens, w.Hasher, w.Uow, w.Clock).HandleAsync(new LogoutCommand(first.RefreshToken), default).GetAwaiter().GetResult();
            return w.Refresh(first.RefreshToken).Failure is not null;
        });
        check("session: logout everywhere ends every session of the user", () =>
        {
            var w = new World();
            var a = w.SignIn(PhoneText).Value!.Tokens;
            w.Clock.Advance(TimeSpan.FromMinutes(2));
            var b = w.SignIn(PhoneText).Value!.Tokens;
            var userId = w.Users.All.Single().Id;
            var done = new LogoutAllHandler(new TestUser(userId), w.Tokens, w.Uow, w.Clock).HandleAsync(default).GetAwaiter().GetResult();
            return done.IsSuccess && w.Refresh(a.RefreshToken).Failure is not null && w.Refresh(b.RefreshToken).Failure is not null;
        });

        // ---------- Profile (the app saves a new customer's name) ----------
        check("profile: a signed-in customer sets their name and language", () =>
        {
            var w = new World();
            var user = w.AddCustomer();
            var r = new UpdateMeHandler(new TestUser(user.Id), w.Users, w.Uow, w.Clock).HandleAsync(new UpdateMeCommand("  Dara  ", "en"), default).GetAwaiter().GetResult();
            return r.IsSuccess && r.Value!.DisplayName == "Dara" && r.Value.Language == "en" && user.DisplayName == "Dara";
        });
        check("profile: an empty name or an unknown language is refused", () =>
        {
            var w = new World();
            var user = w.AddCustomer();
            var handler = new UpdateMeHandler(new TestUser(user.Id), w.Users, w.Uow, w.Clock);
            bool Refused(UpdateMeCommand c, string code)
            {
                try { handler.HandleAsync(c, default).GetAwaiter().GetResult(); return false; }
                catch (DomainException ex) { return ex.Code == code; }
            }

            return Refused(new UpdateMeCommand(" ", null), "user.name") && Refused(new UpdateMeCommand(null, "fr"), "user.language") && user.DisplayName == "Vuthy";
        });
        check("profile: nobody signed in gets 401", () =>
            new UpdateMeHandler(new TestUser(null), new World().Users, new World().Uow, new World().Clock)
                .HandleAsync(new UpdateMeCommand("X", null), default).GetAwaiter().GetResult().Failure?.Kind == ErrorKind.Unauthorized);

        // ---------- Passwords and second factor ----------
        check("password: the policy refuses short, repetitive and email-based passwords", () =>
            PasswordPolicy.Check("short", "a@b.com") is not null && PasswordPolicy.Check("aaaaaaaaaaaaaaaa", "a@b.com") is not null
            && PasswordPolicy.Check("admin.sokha-2026!", "sokha.admin@camcare.com") is not null && PasswordPolicy.Check("Correct-horse-battery-9", "a@b.com") is null);
        check("password: an admin signs in with email and password", () =>
        {
            var w = new World();
            var admin = w.AddAdmin();
            var r = w.Login(AdminEmail, AdminPassword);
            return r.IsSuccess && w.Issuer.LastMethods.SequenceEqual([AuthMethods.Password]) && admin.HasRole(UserRole.Admin);
        });
        check("password: a wrong password and an unknown email give the same answer", () =>
        {
            var w = new World();
            w.AddAdmin();
            return w.Login(AdminEmail, "wrong-password-123").Failure?.Code == "auth.invalid_credentials" && w.Login("nobody@camcare.com", AdminPassword).Failure?.Code == "auth.invalid_credentials";
        });
        check("password: five wrong passwords lock the account for fifteen minutes", () =>
        {
            var w = new World();
            w.AddAdmin();
            for (var i = 0; i < 5; i++) { w.Login(AdminEmail, "wrong-password-123"); }

            var locked = w.Login(AdminEmail, AdminPassword).Failure?.Code == "auth.locked";
            w.Clock.Advance(TimeSpan.FromMinutes(16));
            return locked && w.Login(AdminEmail, AdminPassword).IsSuccess;
        });
        check("mfa: setup needs a correct code, and works only once", () =>
        {
            var w = new World();
            var admin = w.AddAdmin();
            var begin = w.BeginMfa(admin.Id);
            var secret = Base32.Decode(begin.Value!.SecretBase32);
            var wrong = w.ConfirmMfa(admin.Id, "000000").Failure?.Code;
            var right = w.ConfirmMfa(admin.Id, Totp.Generate(secret, Totp.StepOf(w.Clock.UtcNow)));
            return begin.Value.OtpAuthUri.StartsWith("otpauth://totp/CamCare:", StringComparison.Ordinal) && (wrong == "mfa.code_wrong" || wrong == "mfa.not_started")
                && right.IsSuccess && admin.TotpEnabled && w.BeginMfa(admin.Id).Failure?.Code == "mfa.already_enabled";
        });
        check("mfa: after setup the sign-in needs a code, and a used code is refused", () =>
        {
            var w = new World();
            var admin = w.AddAdmin();
            var secret = Base32.Decode(w.BeginMfa(admin.Id).Value!.SecretBase32);
            w.ConfirmMfa(admin.Id, Totp.Generate(secret, Totp.StepOf(w.Clock.UtcNow)));
            w.Clock.Advance(TimeSpan.FromSeconds(Totp.StepSeconds * 2));

            var none = w.Login(AdminEmail, AdminPassword).Failure?.Code == "auth.mfa_required";
            var wrong = w.Login(AdminEmail, AdminPassword, "000000").Failure?.Code == "auth.invalid_credentials";
            var code = Totp.Generate(secret, Totp.StepOf(w.Clock.UtcNow));
            var good = w.Login(AdminEmail, AdminPassword, code);
            var replay = w.Login(AdminEmail, AdminPassword, code).Failure?.Code == "auth.invalid_credentials";
            return none && wrong && good.IsSuccess && w.Issuer.LastMethods.SequenceEqual([AuthMethods.Password, AuthMethods.Mfa]) && replay;
        });
        check("mfa: the second factor stays in the session after a refresh", () =>
        {
            var w = new World();
            var admin = w.AddAdmin();
            var secret = Base32.Decode(w.BeginMfa(admin.Id).Value!.SecretBase32);
            w.ConfirmMfa(admin.Id, Totp.Generate(secret, Totp.StepOf(w.Clock.UtcNow)));
            w.Clock.Advance(TimeSpan.FromSeconds(Totp.StepSeconds * 2));
            var tokens = w.Login(AdminEmail, AdminPassword, Totp.Generate(secret, Totp.StepOf(w.Clock.UtcNow))).Value!;
            w.Refresh(tokens.RefreshToken);
            return w.Issuer.LastMethods.SequenceEqual([AuthMethods.Password, AuthMethods.Mfa]);
        });
        check("mfa: a customer cannot start an authenticator setup", () =>
        {
            var w = new World();
            w.SignIn(PhoneText);
            var customer = w.Users.All.Single();
            return w.BeginMfa(customer.Id).Failure?.Kind == ErrorKind.Forbidden;
        });
        check("totp: matches the RFC 6238 test vectors", () =>
        {
            var secret = System.Text.Encoding.ASCII.GetBytes("12345678901234567890");
            return Totp.Generate(secret, 59 / 30) == "287082" && Totp.Generate(secret, 1111111109 / 30) == "081804"
                && Totp.Generate(secret, 1111111111 / 30) == "050471" && Totp.Generate(secret, 1234567890 / 30) == "005924"
                && Totp.Generate(secret, 2000000000 / 30) == "279037";
        });
        check("totp: allows one step of clock drift but not two", () =>
        {
            var secret = RandomNumberGenerator.GetBytes(20);
            var now = new DateTimeOffset(2026, 12, 10, 3, 0, 0, TimeSpan.Zero);
            var step = Totp.StepOf(now);
            return Totp.TryVerify(secret, Totp.Generate(secret, step - 1), now, out _) && Totp.TryVerify(secret, Totp.Generate(secret, step + 1), now, out _)
                && !Totp.TryVerify(secret, Totp.Generate(secret, step + 2), now, out _) && !Totp.TryVerify(secret, "12345", now, out _);
        });
        check("totp: Base32 round trips", () =>
        {
            var data = RandomNumberGenerator.GetBytes(20);
            return Base32.Decode(Base32.Encode(data)).SequenceEqual(data) && Base32.Encode(System.Text.Encoding.ASCII.GetBytes("foobar")) == "MZXW6YTBOI";
        });

        // ---------- Hashing and randomness ----------
        check("hash: a password verifies, a wrong one does not, and each hash has its own salt", () =>
        {
            var hasher = new Pbkdf2PasswordHasher();
            var a = hasher.Hash("Correct-horse-battery-9");
            var b = hasher.Hash("Correct-horse-battery-9");
            return a != b && hasher.Verify("Correct-horse-battery-9", a, out var rehash) && !rehash && !hasher.Verify("Correct-horse-battery-8", a, out _) && a.StartsWith("pbkdf2-sha512$210000$", StringComparison.Ordinal);
        });
        check("hash: an old hash with fewer rounds verifies and is marked for upgrade", () =>
        {
            var salt = RandomNumberGenerator.GetBytes(16);
            var old = Rfc2898DeriveBytes.Pbkdf2("Correct-horse-battery-9", salt, 1000, HashAlgorithmName.SHA512, 32);
            var text = $"pbkdf2-sha512$1000${Convert.ToBase64String(salt)}${Convert.ToBase64String(old)}";
            return new Pbkdf2PasswordHasher().Verify("Correct-horse-battery-9", text, out var rehash) && rehash;
        });
        check("hash: damaged or foreign hash text is refused, not an error", () =>
        {
            var hasher = new Pbkdf2PasswordHasher();
            return !hasher.Verify("x", "garbage", out _) && !hasher.Verify("x", "pbkdf2-sha512$1$@@@$@@@", out _) && !hasher.Verify(new string('a', 300), hasher.Hash("a"), out _);
        });
        check("hash: the keyed hasher is stable, depends on the key and the purpose", () =>
        {
            var one = new SecretHasher(RandomNumberGenerator.GetBytes(32));
            var two = new SecretHasher(RandomNumberGenerator.GetBytes(32));
            return one.HashOtp(Phone, "123456") == one.HashOtp(Phone, "123456") && one.HashOtp(Phone, "123456") != two.HashOtp(Phone, "123456")
                && one.HashOtp(Phone, "123456") != one.HashOtp("+85598765432", "123456") && one.HashRefreshToken("abc") != one.HashOtp("abc", "");
        });
        check("hash: a short key is refused", () =>
        {
            try { _ = new SecretHasher(new byte[8]); return false; }
            catch (ArgumentException) { return true; }
        });
        check("random: codes are six digits and tokens are long and URL-safe", () =>
        {
            var random = new SecureRandom();
            var codes = Enumerable.Range(0, 300).Select(_ => random.OtpCode()).ToList();
            var tokens = Enumerable.Range(0, 50).Select(_ => random.Token()).ToList();
            return codes.All(c => c.Length == 6 && c.All(char.IsAsciiDigit)) && codes.Distinct().Count() > 250
                && tokens.All(t => t.Length >= 43 && t.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')) && tokens.Distinct().Count() == 50;
        });

        // ---------- Provider verification ----------
        check("provider: submitting gives the provider role and a pending application", () =>
        {
            var w = new World();
            var user = w.AddCustomer();
            var r = w.Submit(user.Id, ["national_id", "certificate_or_reference"]);
            return r.IsSuccess && r.Value!.Status == ProviderStatus.Pending && user.HasRole(UserRole.Provider) && w.Providers.All.Single().Documents.Count == 2;
        });
        check("provider: a missing required document is refused", () =>
        {
            var w = new World();
            var user = w.AddCustomer();
            try { w.Submit(user.Id, ["national_id"]); return false; }
            catch (DomainException ex) { return ex.Code == "provider.documents_missing"; }
        });
        check("provider: an unknown category is refused", () =>
        {
            var w = new World();
            var user = w.AddCustomer();
            return w.Submit(user.Id, ["national_id", "certificate_or_reference"], [Guid.NewGuid()]).Failure?.Code == "provider.category_unknown";
        });
        check("provider: only an admin with a second factor can decide", () =>
        {
            var w = new World();
            var user = w.AddCustomer();
            w.Submit(user.Id, ["national_id", "certificate_or_reference"]);
            return w.Decide(new TestUser(Guid.NewGuid(), [Roles.Customer], []), user.Id, true).Failure?.Kind == ErrorKind.Forbidden
                && w.Decide(new TestUser(Guid.NewGuid(), [Roles.Admin], [AuthMethods.Password]), user.Id, true).Failure?.Kind == ErrorKind.Forbidden;
        });
        check("provider: approval verifies the provider and records who decided", () =>
        {
            var w = new World();
            var user = w.AddCustomer();
            w.Submit(user.Id, ["national_id", "certificate_or_reference"]);
            var adminId = Guid.NewGuid();
            var r = w.Decide(new TestUser(adminId, [Roles.Admin], [AuthMethods.Password, AuthMethods.Mfa]), user.Id, true);
            var app = w.Providers.All.Single();
            return r.Value!.Status == ProviderStatus.Verified && app.VerifiedAt is not null && app.Documents.All(d => d.Status == DocStatus.Approved && d.ReviewedBy == adminId)
                && app.Verifications.Single().DecidedBy == adminId && w.Audit.Entries.Contains("provider.approved");
        });
        check("provider: rejection needs a reason, then the provider can resubmit", () =>
        {
            var w = new World();
            var user = w.AddCustomer();
            w.Submit(user.Id, ["national_id", "certificate_or_reference"]);
            var admin = new TestUser(Guid.NewGuid(), [Roles.Admin], [AuthMethods.Mfa]);
            var noReason = Throws(() => w.Decide(admin, user.Id, false, " "), "provider.reject_reason");
            var rejected = w.Decide(admin, user.Id, false, "The ID photo is blurry.").Value!.Status == ProviderStatus.Rejected;
            var again = w.Submit(user.Id, ["national_id", "certificate_or_reference"]);
            return noReason && rejected && again.Value!.Status == ProviderStatus.Pending && w.Providers.All.Single().Verifications.Count == 2;
        });
        check("provider: an application cannot be decided twice", () =>
        {
            var w = new World();
            var user = w.AddCustomer();
            w.Submit(user.Id, ["national_id", "certificate_or_reference"]);
            var admin = new TestUser(Guid.NewGuid(), [Roles.Admin], [AuthMethods.Mfa]);
            w.Decide(admin, user.Id, true);
            return Throws(() => w.Decide(admin, user.Id, true), "provider.not_pending");
        });
        check("provider: an application may only list the applicant's own uploaded files", () =>
        {
            var w = new World();
            var user = w.AddCustomer();
            var other = Guid.NewGuid();
            var result = new SubmitProviderApplicationHandler(new TestUser(user.Id), w.Users, w.Providers, w.Audit, w.Uow, w.Clock).HandleAsync(
                new SubmitProviderApplicationCommand("Vuthy Air Care", ProviderType.Individual, null,
                    [new ApplicationDocument("national_id", $"{ProviderDocumentFiles.Prefix(other)}{Guid.NewGuid():N}.pdf")], [MemProviders.CategoryId]), default).GetAwaiter().GetResult();
            return result.Failure?.Code == "provider.document_unknown" && w.Providers.All.Count == 0
                && !ProviderDocumentFiles.BelongsTo($"{ProviderDocumentFiles.Prefix(user.Id)}../x.pdf", user.Id)
                && ProviderDocumentFiles.IsDocType("national_id") && !ProviderDocumentFiles.IsDocType("National ID");
        });
        check("provider: documents upload as cleaned photos or PDFs into the applicant's folder", () =>
        {
            var storage = new MemStorage();
            var userId = Guid.NewGuid();
            var upload = new UploadProviderDocumentHandler(new TestUser(userId), storage);
            var photo = upload.HandleAsync("national_id", TestImages.JpegWithGps(1), default).GetAwaiter().GetResult().Value!;
            var pdf = upload.HandleAsync("certificate_or_reference", "%PDF-1.4 test"u8.ToArray(), default).GetAwaiter().GetResult().Value!;
            var exe = upload.HandleAsync("national_id", [0x4D, 0x5A, 0x90, 0x00], default).GetAwaiter().GetResult();
            var stored = storage.Files[photo.FileKey].Bytes;
            return ProviderDocumentFiles.BelongsTo(photo.FileKey, userId) && photo.ContentType == "image/jpeg"
                && !System.Text.Encoding.ASCII.GetString(stored).Contains("GPS", StringComparison.Ordinal)
                && pdf.ContentType == "application/pdf" && pdf.FileKey.EndsWith(".pdf", StringComparison.Ordinal)
                && exe.Failure?.Code == "provider.document_file_type";
        });
        check("provider: the applicant reads their status, and the reason after a rejection", () =>
        {
            var w = new World();
            var user = w.AddCustomer();
            var read = () => new GetMyApplicationHandler(new TestUser(user.Id), w.Providers).HandleAsync(default).GetAwaiter().GetResult();
            var none = read().Failure?.Code == "provider.no_application";
            w.Submit(user.Id, ["national_id", "certificate_or_reference"]);
            var pending = read().Value!;
            w.Decide(new TestUser(Guid.NewGuid(), [Roles.Admin], [AuthMethods.Mfa]), user.Id, false, "Blurry ID photo");
            var rejected = read().Value!;
            return none && pending.Status == ProviderStatus.Pending && pending.Documents.Count == 2 && pending.DecisionNote is null
                && rejected.Status == ProviderStatus.Rejected && rejected.DecisionNote == "Blurry ID photo"
                && rejected.Documents.All(d => d.Status == DocStatus.Rejected);
        });
        check("provider: a draft cannot jump to verified, and suspend and reinstate work", () =>
        {
            var app = ProviderApplication.Start(Guid.NewGuid(), "Air Care", ProviderType.Individual, null, DateTimeOffset.UtcNow);
            var jump = Throws(() => app.Approve(Guid.NewGuid(), null, DateTimeOffset.UtcNow), "provider.not_pending");
            app.Submit([new ApplicationDocument("national_id", "k1")], [Guid.NewGuid()], ["national_id"], DateTimeOffset.UtcNow);
            app.Approve(Guid.NewGuid(), null, DateTimeOffset.UtcNow);
            app.Suspend(DateTimeOffset.UtcNow);
            var suspended = app.Status == ProviderStatus.Suspended;
            app.Reinstate(DateTimeOffset.UtcNow);
            return jump && suspended && app.Status == ProviderStatus.Verified;
        });
        check("provider: only an admin with a second factor sees the pending list", () =>
        {
            var w = new World();
            var user = w.AddCustomer();
            w.Submit(user.Id, ["national_id", "certificate_or_reference"]);
            var denied = new ListPendingApplicationsHandler(new TestUser(Guid.NewGuid(), [Roles.Admin], []), w.Providers).HandleAsync(default).GetAwaiter().GetResult();
            var allowed = new ListPendingApplicationsHandler(new TestUser(Guid.NewGuid(), [Roles.Admin], [AuthMethods.Mfa]), w.Providers).HandleAsync(default).GetAwaiter().GetResult();
            return denied.Failure?.Kind == ErrorKind.Forbidden && allowed.Value!.Count == 1;
        });
        check("provider: a waiting application can be changed; documents not sent again stay, a replaced file is deleted", () =>
        {
            var w = new World();
            var user = w.AddCustomer();
            w.Submit(user.Id, ["national_id", "certificate_or_reference"]);
            var app = w.Providers.All[0];
            var storage = new MemStorage();
            var oldId = app.Documents.Single(d => d.DocType == "national_id").FileKey;
            storage.PutAsync(oldId, [1], "application/pdf", default).GetAwaiter().GetResult();
            var newId = $"{ProviderDocumentFiles.Prefix(user.Id)}{Guid.NewGuid():N}.pdf";
            var changed = w.Change(user.Id, storage, "Vuthy Cooling", new ApplicationDocument("national_id", newId));
            return changed.Value?.Status == ProviderStatus.Pending && app.BusinessName == "Vuthy Cooling" && app.Verifications.Count == 1
                && app.Documents.Count == 2 && app.Documents.Single(d => d.DocType == "national_id").FileKey == newId && !storage.Files.ContainsKey(oldId);
        });
        check("provider: an approved application cannot be changed", () =>
        {
            var w = new World();
            var user = w.AddCustomer();
            w.Submit(user.Id, ["national_id", "certificate_or_reference"]);
            w.Decide(new TestUser(Guid.NewGuid(), [Roles.Admin], [AuthMethods.Mfa]), user.Id, true);
            var app = w.Providers.All[0];
            return w.Change(user.Id, new MemStorage(), "Someone Else").Failure?.Code == "provider.already_decided" && app.BusinessName == "Vuthy Air Care"
                && Throws(() => app.SetDetails("Someone Else", ProviderType.Company, null, DateTimeOffset.UtcNow), "provider.already_decided");
        });
        check("provider: an admin cannot decide on a version they have not read", () =>
        {
            var w = new World();
            var user = w.AddCustomer();
            w.Submit(user.Id, ["national_id", "certificate_or_reference"]);
            var admin = new TestUser(Guid.NewGuid(), [Roles.Admin], [AuthMethods.Mfa]);
            var seen = w.Providers.All[0].UpdatedAt;
            w.Clock.Advance(TimeSpan.FromMinutes(1));
            w.Change(user.Id, new MemStorage(), "Vuthy Cooling");
            var stale = w.Decide(admin, user.Id, true, null, seen);
            var fresh = w.Decide(admin, user.Id, true, null, w.Providers.All[0].UpdatedAt);
            return stale.Failure?.Code == "provider.changed" && fresh.Value?.Status == ProviderStatus.Verified;
        });
        check("provider: a decided application leaves the queue and stays in the admin's history", () =>
        {
            var w = new World();
            var user = w.AddCustomer();
            w.Submit(user.Id, ["national_id", "certificate_or_reference"]);
            var admin = new TestUser(Guid.NewGuid(), [Roles.Admin], [AuthMethods.Mfa]);
            var history = new ListDecidedApplicationsHandler(admin, w.Providers);
            var before = history.HandleAsync(false, null, null, null, default).GetAwaiter().GetResult().Value!.Total;
            w.Providers.All[0].Reject(admin.UserId!.Value, "The ID photo is blurry.", DateTimeOffset.UtcNow);
            var rejected = history.HandleAsync(false, null, null, null, default).GetAwaiter().GetResult().Value!;
            var approved = history.HandleAsync(true, null, null, null, default).GetAwaiter().GetResult().Value!;
            var other = history.HandleAsync(false, "no such name", null, null, default).GetAwaiter().GetResult().Value!;
            var denied = new ListDecidedApplicationsHandler(new TestUser(Guid.NewGuid(), [Roles.Admin], []), w.Providers).HandleAsync(false, null, null, null, default).GetAwaiter().GetResult();
            return before == 0 && rejected.Total == 1 && rejected.Items[0].Note == "The ID photo is blurry." && approved.Total == 0 && other.Total == 0
                && denied.Failure?.Kind == ErrorKind.Forbidden;
        });
    }

    private const string AdminEmail = "sokha.admin@camcare.com";
    private const string AdminPassword = "Correct-horse-battery-9";

    private static string? Parse(string text) => PhoneNumber.TryParse(text, out var phone) ? phone.E164 : null;

    private static bool Throws(Action action, string code)
    {
        try { action(); return false; }
        catch (DomainException ex) { return ex.Code == code; }
    }
}

// ----------------------------------------------------------------------------------------------------------------------
// In-memory stand-ins
// ----------------------------------------------------------------------------------------------------------------------

internal sealed class MutableClock : IClock
{
    public DateTimeOffset UtcNow { get; private set; } = new(2026, 12, 10, 3, 0, 0, TimeSpan.Zero);

    public void Advance(TimeSpan by) => UtcNow += by;
}

internal sealed class TestUser(Guid? id, string[]? roles = null, string[]? methods = null) : ICurrentUser
{
    public Guid? UserId => id;
    public bool IsInRole(string role) => roles?.Contains(role) ?? false;
    public bool HasAuthMethod(string method) => methods?.Contains(method) ?? false;
}

internal sealed class MemUsers : IUserRepository
{
    public List<User> All { get; } = [];
    public Task<User?> FindByIdAsync(Guid id, CancellationToken ct) => Task.FromResult(All.FirstOrDefault(u => u.Id == id));
    public Task<User?> FindByPhoneAsync(string phone, CancellationToken ct) => Task.FromResult(All.FirstOrDefault(u => u.Phone == phone));
    public Task<User?> FindByEmailAsync(string email, CancellationToken ct) => Task.FromResult(All.FirstOrDefault(u => u.Email == email));
    public Task AddAsync(User user, CancellationToken ct) { All.Add(user); return Task.CompletedTask; }
}

internal sealed class MemOtps : IOtpRepository
{
    public List<OtpChallenge> All { get; } = [];
    public Task AddAsync(OtpChallenge c, CancellationToken ct) { All.Add(c); return Task.CompletedTask; }
    public Task<OtpChallenge?> FindOpenAsync(string phone, DateTimeOffset now, CancellationToken ct) =>
        Task.FromResult(All.Where(c => c.Phone == phone && c.IsOpen(now)).OrderByDescending(c => c.CreatedAt).FirstOrDefault());
    public Task<int> CountSinceAsync(string phone, DateTimeOffset since, CancellationToken ct) => Task.FromResult(All.Count(c => c.Phone == phone && c.CreatedAt >= since));
    public Task<DateTimeOffset?> LastCreatedAsync(string phone, CancellationToken ct) =>
        Task.FromResult(All.Where(c => c.Phone == phone).Select(c => (DateTimeOffset?)c.CreatedAt).OrderByDescending(t => t).FirstOrDefault());
}

internal sealed class MemTokens : IRefreshTokenRepository
{
    public List<RefreshToken> All { get; } = [];
    public Task AddAsync(RefreshToken t, CancellationToken ct) { All.Add(t); return Task.CompletedTask; }
    public Task<RefreshToken?> FindByHashAsync(string hash, CancellationToken ct) => Task.FromResult(All.FirstOrDefault(t => t.TokenHash == hash));
    public Task<bool> HasLiveTokenAsync(Guid family, DateTimeOffset now, CancellationToken ct) => Task.FromResult(All.Any(t => t.FamilyId == family && !t.IsRevoked && !t.IsExpired(now)));
    public Task RevokeFamilyAsync(Guid family, DateTimeOffset now, CancellationToken ct)
    {
        foreach (var t in All.Where(t => t.FamilyId == family && !t.IsRevoked)) { t.Revoke(now); }
        return Task.CompletedTask;
    }

    public Task RevokeAllForUserAsync(Guid userId, DateTimeOffset now, CancellationToken ct)
    {
        foreach (var t in All.Where(t => t.UserId == userId && !t.IsRevoked)) { t.Revoke(now); }
        return Task.CompletedTask;
    }
}

internal sealed class MemProviders : IProviderApplicationRepository
{
    public static readonly Guid CategoryId = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
    public List<ProviderApplication> All { get; } = [];
    public Task<ProviderApplication?> FindAsync(Guid id, CancellationToken ct) => Task.FromResult(All.FirstOrDefault(a => a.Id == id));
    public Task AddAsync(ProviderApplication a, CancellationToken ct) { All.Add(a); return Task.CompletedTask; }
    public Task<IReadOnlyList<PendingApplicationSummary>> ListPendingAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<PendingApplicationSummary>>(All.Where(a => a.Status == ProviderStatus.Pending)
            .Select(a => new PendingApplicationSummary(a.Id, a.BusinessName, a.Type, a.Verifications[^1].SubmittedAt, a.Documents.Count)).ToList());
    public Task<(IReadOnlyList<DecidedApplicationSummary> Items, int Total)> ListDecidedAsync(bool approved, string? search, int page, int pageSize, CancellationToken ct)
    {
        var found = All.Where(a => approved ? a.Status is ProviderStatus.Verified or ProviderStatus.Suspended : a.Status == ProviderStatus.Rejected)
            .Where(a => search is null || a.BusinessName.Contains(search, StringComparison.OrdinalIgnoreCase))
            .Select(a => (a, last: a.Verifications.LastOrDefault(v => v.DecidedAt != null)))
            .OrderByDescending(x => x.last?.DecidedAt ?? x.a.UpdatedAt).ToList();
        return Task.FromResult<(IReadOnlyList<DecidedApplicationSummary>, int)>((found.Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new DecidedApplicationSummary(x.a.Id, x.a.BusinessName, x.a.Type, x.a.Status, x.last?.SubmittedAt, x.last?.DecidedAt, x.last is null ? null : "Admin", x.last?.DecisionNote)).ToList(), found.Count));
    }

    public Task<int> CountActiveCategoriesAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct) => Task.FromResult(ids.Count(id => id == CategoryId));
    public Task<IReadOnlyCollection<string>> RequiredDocTypesAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct) =>
        Task.FromResult<IReadOnlyCollection<string>>(["national_id", "certificate_or_reference"]);
}

internal sealed class MemSender : IOtpSender
{
    public string? LastCode { get; private set; }
    public Task SendAsync(PhoneNumber phone, string code, CancellationToken ct) { LastCode = code; return Task.CompletedTask; }
}

internal sealed class MemIssuer : IAccessTokenIssuer
{
    public IReadOnlyList<string> LastMethods { get; private set; } = [];
    public AccessToken Issue(User user, IReadOnlyCollection<string> methods, DateTimeOffset now)
    {
        LastMethods = methods.ToList();
        return new AccessToken("access-" + user.Id, now.AddMinutes(15));
    }
}

internal sealed class MemProtector : ITotpSecretProtector
{
    public string Protect(byte[] secret) => Convert.ToBase64String(secret);
    public byte[] Unprotect(string value) => Convert.FromBase64String(value);
}

internal sealed class MemAudit : IAuditLog
{
    public List<string> Entries { get; } = [];
    public Task RecordAsync(Guid? actor, string action, string type, Guid? id, CancellationToken ct) { Entries.Add(action); return Task.CompletedTask; }
}

internal sealed class MemUow : IUnitOfWork
{
    public Task SaveChangesAsync(CancellationToken ct) => Task.CompletedTask;
    public Task CheckpointAsync(CancellationToken ct) => Task.CompletedTask;
}

/// <summary>One complete set of stand-ins, wired to the real handlers and the real hashing code.</summary>
internal sealed class World
{
    public MutableClock Clock { get; } = new();
    public MemUsers Users { get; } = new();
    public MemOtps Otps { get; } = new();
    public MemTokens Tokens { get; } = new();
    public MemProviders Providers { get; } = new();
    public MemSender Sender { get; } = new();
    public MemIssuer Issuer { get; } = new();
    public MemAudit Audit { get; } = new();
    public MemUow Uow { get; } = new();
    public MemProtector Protector { get; } = new();
    public SecretHasher Hasher { get; } = new(RandomNumberGenerator.GetBytes(32));
    public Pbkdf2PasswordHasher Passwords { get; } = new();
    public SecureRandom Random { get; } = new();

    private SessionService Sessions => new(Tokens, Issuer, Random, Hasher, Clock, new AuthSettings(TimeSpan.FromMinutes(15), TimeSpan.FromDays(30)));

    public Result<OtpRequested> RequestOtp(string phone) =>
        new RequestOtpHandler(Otps, Hasher, Random, Sender, Uow, Clock).HandleAsync(new RequestOtpCommand(phone), default).GetAwaiter().GetResult();

    public Result<SignedIn> Verify(string phone, string code, string? name = null) =>
        new VerifyOtpHandler(Users, Otps, Hasher, Sessions, Uow, Audit, Clock).HandleAsync(new VerifyOtpCommand(phone, code, name), default).GetAwaiter().GetResult();

    public Result<SignedIn> SignIn(string phone, string? name = null)
    {
        var requested = RequestOtp(phone);
        return requested.IsSuccess ? Verify(phone, Sender.LastCode!, name) : Result.Fail<SignedIn>(requested.Failure!.Kind, requested.Failure.Code, requested.Failure.Message);
    }

    public Result<SessionTokens> Refresh(string token) =>
        new RefreshHandler(Tokens, Users, Hasher, Sessions, Uow, Audit, Clock).HandleAsync(new RefreshCommand(token), default).GetAwaiter().GetResult();

    public Result<SessionTokens> Login(string email, string password, string? totp = null) =>
        new PasswordLoginHandler(Users, Passwords, Protector, Sessions, Uow, Audit, Clock).HandleAsync(new PasswordLoginCommand(email, password, totp), default).GetAwaiter().GetResult();

    public User AddAdmin()
    {
        var admin = User.RegisterAdmin("sokha.admin@camcare.com", Passwords.Hash("Correct-horse-battery-9"), "Admin", Clock.UtcNow);
        Users.All.Add(admin);
        return admin;
    }

    public User AddCustomer()
    {
        var phone = PhoneNumber.TryParse("012 345 678", out var p) ? p : default;
        var user = User.RegisterWithPhone(phone, "Vuthy", Clock.UtcNow);
        Users.All.Add(user);
        return user;
    }

    public Result<TotpEnrollment> BeginMfa(Guid userId) =>
        new BeginTotpEnrollmentHandler(new TestUser(userId, Users.All.First(u => u.Id == userId).Roles.Select(Roles.Name).ToArray()), Users, Random, Protector, Uow, Clock).HandleAsync(default).GetAwaiter().GetResult();

    public Result<bool> ConfirmMfa(Guid userId, string code) =>
        new ConfirmTotpHandler(new TestUser(userId, [Roles.Admin]), Users, Protector, Audit, Uow, Clock).HandleAsync(new ConfirmTotpCommand(code), default).GetAwaiter().GetResult();

    public Result<ApplicationStatusView> Submit(Guid userId, string[] docTypes, Guid[]? categories = null) =>
        new SubmitProviderApplicationHandler(new TestUser(userId), Users, Providers, Audit, Uow, Clock).HandleAsync(
            new SubmitProviderApplicationCommand("Vuthy Air Care", ProviderType.Individual, null,
                docTypes.Select(t => new ApplicationDocument(t, $"{ProviderDocumentFiles.Prefix(userId)}{Guid.NewGuid():N}.pdf")).ToList(), categories ?? [MemProviders.CategoryId]), default).GetAwaiter().GetResult();

    public Result<ApplicationStatusView> Decide(ICurrentUser actor, Guid providerId, bool approve, string? reason = null, DateTimeOffset? seen = null) =>
        new DecideProviderApplicationHandler(actor, Providers, Audit, Uow, Clock).HandleAsync(new DecideProviderApplicationCommand(providerId, approve, reason, seen), default).GetAwaiter().GetResult();

    public Result<ApplicationStatusView> Change(Guid userId, IFileStorage storage, string name, params ApplicationDocument[] documents) =>
        new ChangeProviderApplicationHandler(new TestUser(userId), Providers, storage, Audit, Uow, Clock).HandleAsync(
            new SubmitProviderApplicationCommand(name, ProviderType.Individual, null, documents, [MemProviders.CategoryId]), default).GetAwaiter().GetResult();
}
