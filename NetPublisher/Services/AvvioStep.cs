namespace NetPublisher.Services
{
    /// <summary>Passo di avanzamento avvio (percentuale + messaggio servizio).</summary>
    public sealed class AvvioStep
    {
        public int Percentuale { get; private set; }
        public string Messaggio { get; private set; }

        public AvvioStep(int percentuale, string messaggio)
        {
            Percentuale = percentuale;
            Messaggio = messaggio ?? "";
        }
    }
}
