namespace Questline.Infrastructure;

/// <summary>Singleton: tells every open circuit that an enrollment's progress changed.</summary>
public class ProgressNotifier
{
    public event Action<int>? ProgressChanged;

    public void Notify(int enrollmentId) => ProgressChanged?.Invoke(enrollmentId);
}
