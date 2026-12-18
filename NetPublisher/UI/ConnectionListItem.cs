namespace NetPublisher.UI
{
    public sealed class ConnectionListItem
    {
        public string Id { get; }
        public string Display { get; }
        public ConnectionListItem(string id, string display)
        {
            Id = id;
            Display = display ?? "";
        }
        public override string ToString() { return Display; }
    }
}
