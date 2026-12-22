namespace SnackPOS.Core;

/// <summary>
/// A problem the user can fix (e.g. "Please type a name."). The message is plain language and is
/// shown on screen as-is. Any other exception is a bug: the UI shows a generic message and logs the details.
/// </summary>
public sealed class UserFacingException(string message) : Exception(message);
