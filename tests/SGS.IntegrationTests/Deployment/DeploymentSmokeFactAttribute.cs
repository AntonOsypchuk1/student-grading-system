namespace SGS.IntegrationTests.Deployment;

[AttributeUsage(AttributeTargets.Method)]
public sealed class DeploymentSmokeFactAttribute : FactAttribute
{
    public DeploymentSmokeFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("SGS_RUN_DEPLOYMENT_SMOKE") != "1")
        {
            Skip = "Requires an explicitly opted-in disposable Compose deployment.";
        }
    }
}
