namespace SGS.Grading;

// Controlled experiments retain zero temperature unless the model explicitly does not support it.
// Null means omit the parameter entirely, not send JSON null or claim a zero temperature.
public static class ControlledModelParameters
{
    public static double? GetTemperature(string model) => model switch
    {
        "anthropic/claude-haiku-5.5" => null,
        _ => 0.0
    };
}
