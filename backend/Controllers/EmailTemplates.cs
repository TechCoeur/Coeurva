namespace Coeurva.Api.Controllers;

internal static class EmailTemplates
{
    // CSS block extracted so CSS braces don't conflict with C# string interpolation
    private const string PrintStyle =
        "<style>@media print { body { -webkit-print-color-adjust: exact; print-color-adjust: exact; } }</style>";

    internal static string PlanLabel(string tier) => tier.ToLowerInvariant() switch
    {
        "pro"        => "Pro",
        "business"   => "Business",
        "enterprise" => "Enterprise",
        _            => "Starter",  // covers "starter" and legacy "free"
    };

    internal static string BuildWelcomeEmail(
        string firstName, string businessName,
        string email, string? phone,
        string planTier, string? setupLink,
        string cancelLink, string wrongInfoLink, string appUrl,
        bool isResend = false)
    {
        var planLabel  = PlanLabel(planTier);
        var headingMsg = isResend
            ? $"Your account has been updated, {firstName}!"
            : $"Welcome to Coeurva, {firstName}!";
        var subMsg = isResend
            ? $"Our support team has updated your account details for <strong>{businessName}</strong>. Please review the information below and choose how to proceed."
            : $"Your account for <strong>{businessName}</strong> has been created by our support team. Please review the details below and choose how to proceed.";

        var phoneRow = phone is not null
            ? $"<tr><td style=\"width:120px;padding:5px 0;font-size:13px;color:#6B7280;vertical-align:top;font-family:Arial,Helvetica,sans-serif;\">Phone</td><td style=\"padding:5px 0;font-size:13px;color:#1C2A4A;font-family:Arial,Helvetica,sans-serif;\">{phone}</td></tr>"
            : string.Empty;

        var ctaBlock = setupLink is not null
            ? $"<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin-bottom:24px;\"><tr><td bgcolor=\"#14408C\" style=\"background-color:#14408C;border-radius:6px;\"><a href=\"{setupLink}\" style=\"display:inline-block;background-color:#14408C;color:#ffffff;padding:14px 32px;text-decoration:none;font-size:15px;font-weight:700;border-radius:6px;font-family:Arial,Helvetica,sans-serif;\">Complete My Onboarding</a></td></tr></table>"
            : "<p style=\"margin:0 0 24px;font-size:13px;color:#EF4444;font-family:Arial,Helvetica,sans-serif;\">We couldn't generate your setup link. Please contact <a href=\"mailto:support@coeurva.com\" style=\"color:#14408C;\">support@coeurva.com</a>.</p>";

        var steps =
            Step(1, "Set your password", "Click &ldquo;Complete My Onboarding&rdquo; below to set a secure password. This link is valid for 7 days.") +
            Step(2, "Log in to Coeurva", $"Once your password is set, log in at {appUrl} using your email address.") +
            Step(3, "Complete your profile", "You'll be guided through a short setup to add any remaining business details.");

        var title = isResend ? "Your Coeurva account has been updated" : "Welcome to Coeurva";

        return $"""
        <!DOCTYPE html>
        <html lang="en" xmlns="http://www.w3.org/1999/xhtml">
        <head>
          <meta charset="utf-8" />
          <meta name="viewport" content="width=device-width, initial-scale=1.0" />
          <meta name="color-scheme" content="light" />
          <meta name="supported-color-schemes" content="light" />
          <title>{title}</title>
          {PrintStyle}
        </head>
        <body style="margin:0;padding:0;background-color:#EEF2F8;font-family:Arial,Helvetica,sans-serif;">

          <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" style="background-color:#EEF2F8;">
            <tr>
              <td align="center" style="padding:32px 16px;">

                <!-- Email card: max 600px -->
                <table role="presentation" width="600" cellpadding="0" cellspacing="0" border="0" style="max-width:600px;width:100%;background-color:#ffffff;border-radius:12px;">

                  <!-- Header: white background with Coeurva logo -->
                  <tr>
                    <td bgcolor="#ffffff" align="center" style="background-color:#ffffff;padding:28px 40px 20px;border-radius:12px 12px 0 0;border-bottom:3px solid #14408C;">
                      <img src="{appUrl}/logo-full.svg" alt="Coeurva" width="180" height="55" style="display:block;border:0;width:180px;max-width:180px;" />
                    </td>
                  </tr>

                  <!-- Gradient accent strip (two-cell fallback for Outlook) -->
                  <tr>
                    <td style="padding:0;line-height:0;font-size:0;">
                      <!--[if mso]><table role="presentation" width="100%" cellpadding="0" cellspacing="0"><tr><td width="50%" bgcolor="#14408C" style="height:4px;font-size:0;line-height:0;">&nbsp;</td><td width="50%" bgcolor="#1A7A48" style="height:4px;font-size:0;line-height:0;">&nbsp;</td></tr></table><![endif]-->
                      <!--[if !mso]><!-->
                      <div style="height:4px;background:linear-gradient(90deg,#14408C,#1A7A48);font-size:0;line-height:0;">&nbsp;</div>
                      <!--<![endif]-->
                    </td>
                  </tr>

                  <!-- Body -->
                  <tr>
                    <td style="padding:36px 40px 0 40px;">

                      <h1 style="margin:0 0 10px;font-size:22px;font-weight:700;color:#1C2A4A;font-family:Arial,Helvetica,sans-serif;">{headingMsg}</h1>
                      <p style="margin:0 0 28px;font-size:15px;color:#4B5563;line-height:1.65;font-family:Arial,Helvetica,sans-serif;">{subMsg}</p>

                      <!-- Account summary card -->
                      <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" style="background-color:#F8FAFC;border:1px solid #E2E8F0;border-radius:8px;margin-bottom:24px;">
                        <tr>
                          <td style="padding:20px 24px;">
                            <p style="margin:0 0 14px;font-size:11px;font-weight:700;color:#1C2A4A;text-transform:uppercase;letter-spacing:0.08em;font-family:Arial,Helvetica,sans-serif;">Your Account Details</p>
                            <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0">
                              <tr>
                                <td style="width:120px;padding:5px 0;font-size:13px;color:#6B7280;vertical-align:top;font-family:Arial,Helvetica,sans-serif;">Business</td>
                                <td style="padding:5px 0;font-size:13px;color:#1C2A4A;font-weight:600;font-family:Arial,Helvetica,sans-serif;">{businessName}</td>
                              </tr>
                              <tr>
                                <td style="width:120px;padding:5px 0;font-size:13px;color:#6B7280;vertical-align:top;font-family:Arial,Helvetica,sans-serif;">Email</td>
                                <td style="padding:5px 0;font-size:13px;color:#1C2A4A;font-family:Arial,Helvetica,sans-serif;">{email}</td>
                              </tr>
                              {phoneRow}
                              <tr>
                                <td style="width:120px;padding:5px 0;font-size:13px;color:#6B7280;vertical-align:top;font-family:Arial,Helvetica,sans-serif;">Plan</td>
                                <td style="padding:5px 0;">
                                  <span style="display:inline-block;background-color:#DBEAFE;color:#1E40AF;padding:2px 12px;border-radius:12px;font-size:12px;font-weight:700;font-family:Arial,Helvetica,sans-serif;">{planLabel}</span>
                                </td>
                              </tr>
                            </table>
                          </td>
                        </tr>
                      </table>

                      <!-- Getting started steps -->
                      <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" style="background-color:#EEF4FF;border-radius:8px;margin-bottom:28px;">
                        <tr>
                          <td style="padding:20px 24px;">
                            <p style="margin:0 0 16px;font-size:11px;font-weight:700;color:#1C2A4A;text-transform:uppercase;letter-spacing:0.08em;font-family:Arial,Helvetica,sans-serif;">Getting Started</p>
                            {steps}
                          </td>
                        </tr>
                      </table>

                      <!-- Primary CTA -->
                      {ctaBlock}

                    </td>
                  </tr>

                  <!-- Secondary actions -->
                  <tr>
                    <td style="padding:0 40px 28px 40px;">
                      <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" style="border-top:1px solid #E2E8F0;">
                        <tr>
                          <td style="padding-top:20px;">
                            <p style="margin:0 0 14px;font-size:13px;color:#6B7280;font-family:Arial,Helvetica,sans-serif;">Not ready, or something doesn't look right?</p>
                            <table role="presentation" cellpadding="0" cellspacing="0" border="0">
                              <tr>
                                <td style="padding-right:10px;padding-bottom:8px;">
                                  <a href="{cancelLink}" style="display:inline-block;background-color:#F1F5F9;color:#475569;padding:9px 18px;border-radius:6px;text-decoration:none;font-size:13px;font-weight:600;font-family:Arial,Helvetica,sans-serif;">Cancel Onboarding</a>
                                </td>
                                <td style="padding-bottom:8px;">
                                  <a href="{wrongInfoLink}" style="display:inline-block;background-color:#F1F5F9;color:#475569;padding:9px 18px;border-radius:6px;text-decoration:none;font-size:13px;font-weight:600;font-family:Arial,Helvetica,sans-serif;">Wrong Information Entered</a>
                                </td>
                              </tr>
                            </table>
                          </td>
                        </tr>
                      </table>
                    </td>
                  </tr>

                  <!-- Footer -->
                  <tr>
                    <td bgcolor="#F8FAFC" style="background-color:#F8FAFC;border-top:1px solid #E2E8F0;border-radius:0 0 12px 12px;padding:20px 40px;">
                      <p style="margin:0 0 12px;font-size:12px;color:#94A3B8;line-height:1.6;font-family:Arial,Helvetica,sans-serif;">
                        This email was sent by the Coeurva support team. If you didn't expect this, please contact us at
                        <a href="mailto:support@coeurva.com" style="color:#14408C;text-decoration:none;">support@coeurva.com</a>.
                      </p>
                      <table role="presentation" cellpadding="0" cellspacing="0" border="0">
                        <tr>
                          <td style="vertical-align:middle;padding-right:7px;">
                            <img src="{appUrl}/favicon-techcoeur.png" alt="TechCoeur" width="16" height="16" style="display:block;border:0;" />
                          </td>
                          <td style="vertical-align:middle;">
                            <span style="font-size:12px;color:#94A3B8;font-family:Arial,Helvetica,sans-serif;">Powered by <strong style="color:#94A3B8;">TechCoeur</strong></span>
                          </td>
                        </tr>
                      </table>
                    </td>
                  </tr>

                </table>
              </td>
            </tr>
          </table>

        </body>
        </html>
        """;
    }

    internal static string Step(int n, string title, string desc) =>
        $"<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" style=\"margin-bottom:14px;\">" +
        $"<tr><td style=\"width:30px;vertical-align:top;padding-top:1px;\">" +
        $"<div style=\"width:24px;height:24px;background-color:#14408C;color:#ffffff;text-align:center;border-radius:50%;font-size:12px;font-weight:700;line-height:24px;font-family:Arial,Helvetica,sans-serif;\">{n}</div>" +
        $"</td><td style=\"vertical-align:top;padding-left:12px;\">" +
        $"<strong style=\"display:block;color:#1C2A4A;font-size:14px;font-weight:700;font-family:Arial,Helvetica,sans-serif;\">{title}</strong>" +
        $"<span style=\"display:block;color:#6B7280;font-size:13px;margin-top:3px;line-height:1.5;font-family:Arial,Helvetica,sans-serif;\">{desc}</span>" +
        $"</td></tr></table>";

    internal static string BuildTicketEmail(
        string businessName, string ownerEmail, string? phone, string? message, string appUrl,
        string? requestedEmail = null)
    {
        var phoneRow = phone is not null
            ? $"<tr><td style=\"width:120px;padding:5px 0;font-size:13px;color:#6B7280;vertical-align:top;font-family:Arial,Helvetica,sans-serif;\">Phone</td><td style=\"padding:5px 0;font-size:13px;color:#1C2A4A;font-family:Arial,Helvetica,sans-serif;\">{phone}</td></tr>"
            : string.Empty;

        var requestedEmailBlock = !string.IsNullOrWhiteSpace(requestedEmail)
            ? $"<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" style=\"background-color:#EFF6FF;border:1px solid #BFDBFE;border-radius:8px;margin-bottom:24px;\"><tr><td style=\"padding:16px 20px;\"><p style=\"margin:0 0 4px;font-size:11px;font-weight:700;color:#1D4ED8;text-transform:uppercase;letter-spacing:0.07em;font-family:Arial,Helvetica,sans-serif;\">Requested Email Change</p><p style=\"margin:0;font-size:14px;color:#1E40AF;font-weight:600;font-family:Arial,Helvetica,sans-serif;\">{requestedEmail}</p><p style=\"margin:4px 0 0;font-size:12px;color:#3B82F6;font-family:Arial,Helvetica,sans-serif;\">The tenant wants to use this email instead of <span style=\"text-decoration:line-through;\">{ownerEmail}</span></p></td></tr></table>"
            : string.Empty;

        var messageBlock = !string.IsNullOrWhiteSpace(message)
            ? $"<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" style=\"background-color:#FEFCE8;border:1px solid #FDE68A;border-radius:8px;margin-bottom:24px;\"><tr><td style=\"padding:16px 20px;\"><p style=\"margin:0 0 8px;font-size:11px;font-weight:700;color:#92400E;text-transform:uppercase;letter-spacing:0.07em;font-family:Arial,Helvetica,sans-serif;\">Tenant's Note</p><p style=\"margin:0;font-size:14px;color:#374151;line-height:1.6;font-family:Arial,Helvetica,sans-serif;\">{message}</p></td></tr></table>"
            : string.Empty;

        return $"""
        <!DOCTYPE html>
        <html lang="en" xmlns="http://www.w3.org/1999/xhtml">
        <head>
          <meta charset="utf-8" />
          <meta name="viewport" content="width=device-width, initial-scale=1.0" />
          <meta name="color-scheme" content="light" />
          <meta name="supported-color-schemes" content="light" />
          <title>New Support Ticket — Coeurva</title>
          {PrintStyle}
        </head>
        <body style="margin:0;padding:0;background-color:#EEF2F8;font-family:Arial,Helvetica,sans-serif;">

          <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" style="background-color:#EEF2F8;">
            <tr>
              <td align="center" style="padding:32px 16px;">

                <!-- Email card: max 600px -->
                <table role="presentation" width="600" cellpadding="0" cellspacing="0" border="0" style="max-width:600px;width:100%;background-color:#ffffff;border-radius:12px;">

                  <!-- Header: white background with Coeurva logo -->
                  <tr>
                    <td bgcolor="#ffffff" align="center" style="background-color:#ffffff;padding:28px 40px 20px;border-radius:12px 12px 0 0;border-bottom:3px solid #14408C;">
                      <img src="{appUrl}/logo-full.svg" alt="Coeurva" width="180" height="55" style="display:block;border:0;width:180px;max-width:180px;" />
                    </td>
                  </tr>

                  <!-- Gradient accent strip (two-cell fallback for Outlook) -->
                  <tr>
                    <td style="padding:0;line-height:0;font-size:0;">
                      <!--[if mso]><table role="presentation" width="100%" cellpadding="0" cellspacing="0"><tr><td width="50%" bgcolor="#14408C" style="height:4px;font-size:0;line-height:0;">&nbsp;</td><td width="50%" bgcolor="#1A7A48" style="height:4px;font-size:0;line-height:0;">&nbsp;</td></tr></table><![endif]-->
                      <!--[if !mso]><!-->
                      <div style="height:4px;background:linear-gradient(90deg,#14408C,#1A7A48);font-size:0;line-height:0;">&nbsp;</div>
                      <!--<![endif]-->
                    </td>
                  </tr>

                  <!-- Body -->
                  <tr>
                    <td style="padding:36px 40px 28px 40px;">

                      <!-- Alert banner -->
                      <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" style="background-color:#FFF7ED;border:1px solid #FED7AA;border-radius:8px;margin-bottom:24px;">
                        <tr>
                          <td style="padding:14px 20px;">
                            <p style="margin:0;font-size:14px;font-weight:700;color:#C2410C;font-family:Arial,Helvetica,sans-serif;">New Support Ticket &mdash; Wrong Information Reported</p>
                          </td>
                        </tr>
                      </table>

                      <p style="margin:0 0 20px;font-size:14px;color:#374151;line-height:1.65;font-family:Arial,Helvetica,sans-serif;">
                        A tenant you registered has reported that their account information is incorrect. Please review the details below and make the necessary corrections in the admin portal.
                      </p>

                      <!-- Tenant details card -->
                      <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" style="background-color:#F8FAFC;border:1px solid #E2E8F0;border-radius:8px;margin-bottom:24px;">
                        <tr>
                          <td style="padding:20px 24px;">
                            <p style="margin:0 0 14px;font-size:11px;font-weight:700;color:#1C2A4A;text-transform:uppercase;letter-spacing:0.08em;font-family:Arial,Helvetica,sans-serif;">Tenant Account</p>
                            <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0">
                              <tr>
                                <td style="width:120px;padding:5px 0;font-size:13px;color:#6B7280;vertical-align:top;font-family:Arial,Helvetica,sans-serif;">Business</td>
                                <td style="padding:5px 0;font-size:13px;color:#1C2A4A;font-weight:600;font-family:Arial,Helvetica,sans-serif;">{businessName}</td>
                              </tr>
                              <tr>
                                <td style="width:120px;padding:5px 0;font-size:13px;color:#6B7280;vertical-align:top;font-family:Arial,Helvetica,sans-serif;">Email</td>
                                <td style="padding:5px 0;font-size:13px;color:#1C2A4A;font-family:Arial,Helvetica,sans-serif;">{ownerEmail}</td>
                              </tr>
                              {phoneRow}
                            </table>
                          </td>
                        </tr>
                      </table>

                      <!-- Requested email change -->
                      {requestedEmailBlock}

                      <!-- Tenant's message -->
                      {messageBlock}

                      <!-- CTA -->
                      <table role="presentation" cellpadding="0" cellspacing="0" border="0">
                        <tr>
                          <td bgcolor="#14408C" style="background-color:#14408C;border-radius:6px;">
                            <a href="{appUrl}/admin/onboarding-tickets" style="display:inline-block;background-color:#14408C;color:#ffffff;padding:13px 28px;text-decoration:none;font-size:14px;font-weight:700;border-radius:6px;font-family:Arial,Helvetica,sans-serif;">View Ticket in Admin Portal</a>
                          </td>
                        </tr>
                      </table>

                    </td>
                  </tr>

                  <!-- Footer -->
                  <tr>
                    <td bgcolor="#F8FAFC" style="background-color:#F8FAFC;border-top:1px solid #E2E8F0;border-radius:0 0 12px 12px;padding:20px 40px;">
                      <p style="margin:0 0 12px;font-size:12px;color:#94A3B8;line-height:1.6;font-family:Arial,Helvetica,sans-serif;">
                        This ticket was automatically generated by the Coeurva onboarding system.
                      </p>
                      <table role="presentation" cellpadding="0" cellspacing="0" border="0">
                        <tr>
                          <td style="vertical-align:middle;padding-right:7px;">
                            <img src="{appUrl}/favicon-techcoeur.png" alt="TechCoeur" width="16" height="16" style="display:block;border:0;" />
                          </td>
                          <td style="vertical-align:middle;">
                            <span style="font-size:12px;color:#94A3B8;font-family:Arial,Helvetica,sans-serif;">Powered by <strong style="color:#94A3B8;">TechCoeur</strong></span>
                          </td>
                        </tr>
                      </table>
                    </td>
                  </tr>

                </table>
              </td>
            </tr>
          </table>

        </body>
        </html>
        """;
    }
}
