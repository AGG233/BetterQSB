namespace QSB.OwnershipSync;

internal static class OwnershipRequestGate
{
	public const float RetrySeconds = 0.5f;

	public static bool TryReserve(ref float nextAllowed, float now)
	{
		if (now < nextAllowed)
		{
			return false;
		}
		nextAllowed = now + RetrySeconds;
		return true;
	}
}
