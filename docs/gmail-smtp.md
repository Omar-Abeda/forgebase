# Gmail SMTP setup

1. Sign in to the Gmail account that will send Forgebase emails.
2. In [Google Account security](https://myaccount.google.com/security), enable **2-Step Verification**.
3. Open [App passwords](https://myaccount.google.com/apppasswords), create one named `Forgebase`, and copy the generated password. Use this app password, not your normal Google password.
4. Fill in `Forgebase.API/appsettings.Smtp.Local.json`. On a fresh checkout, copy `appsettings.Smtp.example.json` to that filename first:

   ```json
   {
     "Smtp": {
       "Host": "smtp.gmail.com",
       "Port": 587,
       "Username": "your-account@gmail.com",
       "Password": "your-app-password",
       "FromAddress": "your-account@gmail.com",
       "FromName": "Forgebase"
     }
   }
   ```

5. Restart the API and register a user with a mailbox you can check. Check spam as well as the inbox.

The sender requires STARTTLS. Keep port 587; port 465 uses implicit TLS and is not supported by this implementation. Use the same Gmail address for `Username` and `FromAddress`.

The local configuration file is ignored by Git and excluded from publishing. For deployed applications, supply `Smtp__Host`, `Smtp__Port`, `Smtp__Username`, `Smtp__Password`, `Smtp__FromAddress`, and `Smtp__FromName` through environment variables. Environment variables override the local JSON file.

If App passwords is unavailable, your account may use security-key-only verification, be managed by an organization, or have Advanced Protection enabled. Changing your Google password revokes existing app passwords; generate a replacement afterward. See [Google's app-password instructions](https://support.google.com/accounts/answer/185833) and [Gmail SMTP settings](https://support.google.com/mail/answer/7104828).

Set `Site:Url` in `Forgebase.API/appsettings.json` (or the `Site__Url` environment variable) to the frontend URL. It defaults to `http://localhost:3000`. Registration sends a plain-text email with a link such as `http://localhost:3000/?invitationId=<invitation-id>` and the UTC expiry after the user and invitation transaction commits. It does not include passwords. The future frontend must handle that query parameter; accepting the invitation is not implemented yet.

Emails are queued in the same transaction as the registration or invitation, then sent by a background job. A failed send never undoes the registration. The job retries with backoff, up to 10 attempts; see the Email section of the main README.
