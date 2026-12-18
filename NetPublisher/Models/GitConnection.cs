using System;

namespace NetPublisher.Models
{
    public sealed class GitConnection
    {
        public string Id { get; set; }
        public string Name { get; set; } = "";
        public string Username { get; set; } = "";
        public string PersonalAccessToken { get; set; } = "";

        public static GitConnection CreateNew(string name)
        {
            return new GitConnection
            {
                Id = Guid.NewGuid().ToString("N"),
                Name = name ?? ""
            };
        }
    }
}
