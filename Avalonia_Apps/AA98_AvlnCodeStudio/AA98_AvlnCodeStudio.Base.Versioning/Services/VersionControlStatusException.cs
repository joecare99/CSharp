using System;

namespace AA98_AvlnCodeStudio.Base.Versioning.Services;

/// <summary>Indicates that a repository status could not be obtained reliably.</summary>
public sealed class VersionControlStatusException(string message) : Exception(message)
{
}
