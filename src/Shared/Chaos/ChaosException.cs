namespace Shared.Chaos;

public class ChaosException(string target) : Exception($"Chaos failure injected into {target}.");
