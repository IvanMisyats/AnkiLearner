namespace AnkiLearner.Core.Abstractions;

/// <summary>
/// The AI provider answered, but the answer can't be used: truncated, refused, malformed, empty.
/// Unlike a network error, an outage or a timeout, this can be caused by the request's content,
/// so trying the same words again unchanged may fail again (In context counts it as an attempt).
/// The message never quotes the model's output.
/// </summary>
public class ProviderAnswerException(string message) : InvalidOperationException(message);
