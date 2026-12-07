# Backend configuration

The development profile sends mail through Mailpit. Start it with `docker compose up mailpit`,
then inspect messages at `http://localhost:8025`. The SMTP endpoint is `localhost:1025`.

Configure production mail with the `Email__Smtp__*` environment variables
(`Host`, `Port`, `Username`, `Password`, `EnableSsl`, `FromAddress`, and `FromName`).
Set `PasswordReset__FrontendBaseUrl` to the public HTTPS frontend URL.

Set `DataProtection__KeyDirectory` to a persistent, access-restricted directory shared by all
backend instances. Password-reset links stop working if these keys are lost or an instance cannot
read the same key ring. The frontend URL also determines the allowed CORS origin. The development
profile uses `backend/.data-protection-keys`, which is ignored by Git.

Password reset requests are limited to five per IP address per 15 minutes in each backend process.
When running behind a reverse proxy or multiple instances, configure trusted forwarded addresses and
use a shared rate limiter at the edge.
