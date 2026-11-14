using System;

namespace Kebimsky.TitleBlocks.Services;

/// <summary>A transfer could not satisfy its preservation requirements.</summary>
public sealed class TransferException : Exception
{
    public TransferException(string message) : base(message)
    {
    }

    public TransferException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
