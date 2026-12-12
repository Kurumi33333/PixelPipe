namespace EchoDemo
{
    /// <summary>Decoupled interface implemented by living combat targets so Feedback does not depend on Gameplay.</summary>
    public interface IFeedbackTarget
    {
        bool IsLivingTarget { get; }
    }
}
