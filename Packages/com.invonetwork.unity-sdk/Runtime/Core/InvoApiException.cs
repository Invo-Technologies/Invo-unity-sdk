using System;

namespace InvoSDK
{
    /// <summary>
    /// Thrown when an Invo API call returns a non-2xx status.
    /// Branch on <see cref="StatusCode"/> and <see cref="ErrorCode"/> — never on message text.
    /// The backend error envelope is { error, error_code, error_id, timestamp }.
    /// </summary>
    public class InvoApiException : Exception
    {
        /// <summary>HTTP status code. 0 when the request never reached the server.</summary>
        public long StatusCode { get; }

        /// <summary>Machine-readable code from the response body, e.g. "PHONE_SHARE_APPROVAL_REQUIRED". May be null.</summary>
        public string ErrorCode { get; }

        /// <summary>Support correlation id from the response body. Quote this to Invo support. May be null.</summary>
        public string ErrorId { get; }

        /// <summary>Seconds to wait before retrying, from a 429 response. Null when not rate limited.</summary>
        public int? RetryAfterSeconds { get; }

        /// <summary>Raw response body. May contain PII — do not log verbatim in production.</summary>
        public string Body { get; }

        /// <summary>
        /// True when the server refused the request because it is a duplicate of one already processed.
        /// A 409 <see cref="PasskeyRequiredCode"/> is not a duplicate: see <see cref="IsPasskeyRequired"/>.
        /// </summary>
        public bool IsDuplicate => StatusCode == 409 && !IsPasskeyRequired;

        /// <summary>True when the caller is being rate limited or is inside an anti-abuse lockout.</summary>
        public bool IsRateLimited => StatusCode == 429;

        /// <summary>True when the request never reached the server (offline, DNS, TLS).</summary>
        public bool IsNetworkError => StatusCode == 0;

        public InvoApiException(string message, long statusCode, string errorCode, string errorId,
                                int? retryAfterSeconds, string body)
            : base(message)
        {
            StatusCode = statusCode;
            ErrorCode = errorCode;
            ErrorId = errorId;
            RetryAfterSeconds = retryAfterSeconds;
            Body = body;
        }

        /// <summary>Short, log-safe summary. Excludes the raw body.</summary>
        public override string ToString()
        {
            string code = string.IsNullOrEmpty(ErrorCode) ? "-" : ErrorCode;
            string id = string.IsNullOrEmpty(ErrorId) ? "-" : ErrorId;
            return $"InvoApiException(status={StatusCode}, error_code={code}, error_id={id}): {Message}";
        }

        /// <summary>409 at initiate (and on the retired claim-code routes): the sender has no passkey.</summary>
        public const string PasskeyRequiredCode = "PASSKEY_REQUIRED";

        /// <summary>403 at approve, confirm-receipt or device link: the passkey belongs to another app.</summary>
        public const string PasskeyScopeGameCode = "PASSKEY_SCOPE_GAME";

        /// <summary>Player-facing text for <see cref="PasskeyScopeGameCode"/>, the server's own sentence.</summary>
        public const string PasskeyScopeGameMessage =
            "This passkey was set up in another app and can approve only that app's transactions. " +
            "Set up a passkey here to approve this one.";

        /// <summary>
        /// True for <c>409 PASSKEY_REQUIRED</c>. Nothing was held. On an app that uses the Invo SDK this is
        /// not the first-send path: initiate succeeds with <c>passkey_enrolment_required: true</c> and the
        /// hosted approval page sets up the passkey. Only an app that is not on the SDK, or one that asks for
        /// an emailed code before a player's first passkey, still gets this. The player sets up a passkey,
        /// then you initiate again.
        /// </summary>
        public bool IsPasskeyRequired => ErrorCode == PasskeyRequiredCode;

        /// <summary>
        /// True for <c>403 PASSKEY_SCOPE_GAME</c>: a first passkey that only another app confirmed approves
        /// that app's transactions only. Nothing moved. Show <see cref="PasskeyScopeGameMessage"/>, then start
        /// the hosted approval for the same transaction again; the page sets up a passkey for this game.
        /// </summary>
        public bool IsPasskeyScopeGame => ErrorCode == PasskeyScopeGameCode;
    }
}
