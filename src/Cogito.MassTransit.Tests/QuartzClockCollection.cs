namespace Cogito.MassTransit.Tests
{

    /// <summary>
    /// Tests that set Quartz's clock, which is global, so they run on their own.
    /// </summary>
    [CollectionDefinition(Name, DisableParallelization = true)]
    public class QuartzClockCollection
    {

        public const string Name = "Quartz clock";

    }

}
