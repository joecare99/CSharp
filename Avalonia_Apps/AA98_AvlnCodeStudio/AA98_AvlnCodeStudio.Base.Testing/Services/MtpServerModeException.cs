using System;

namespace AA98_AvlnCodeStudio.Base.Testing.Services;

/// <summary>
/// Reports an MTP server-mode client or JSON-RPC error.
/// </summary>
public sealed class MtpServerModeException : InvalidOperationException
{
    /// <summary>
    /// Initializes a new instance of the <see cref="MtpServerModeException"/> class.
    /// </summary>
    /// <param name="message">The structured client or server error message.</param>
    /// <param name="errorCode">The JSON-RPC error code, if the server provided one.</param>
    /// <param name="innerException">The underlying source-client exception.</param>
    public MtpServerModeException(string message, int? errorCode = null, Exception? innerException = null)
        : base(message, innerException)
    {
        ErrorCode = errorCode;
    }

    /// <summary>
    /// Gets the JSON-RPC server error code, or <see langword="null"/> for client-side errors.
    /// </summary>
    public int? ErrorCode { get; }
}
