using System;
using System.Collections.Generic;
using System.Text;

namespace MonRAG.Shared.Models
{
    public class UserDto
    {
        public string Id { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string Role { get; set; } = "User"; // User, Admin, Auditor
    }

    public class SystemStatusDto
    {
        public string ServiceName { get; set; } = string.Empty;
        public bool IsOnline { get; set; }
        public double LatencyMs { get; set; }
    }
   
}
