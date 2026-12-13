using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using QueryTree.Enums;

namespace QueryTree.Models
{
    public class DatabaseConnection
    {
        [Key]
        public int DatabaseConnectionID { get; set; }

		public int OrganisationId { get; set; }
		public virtual Organisation Organisation { get; set; }

		[Required]
        public DatabaseType Type { get; set; }

        [Required]
        public string Name { get; set; }

        [Required]
        public string Server { get; set; }

        [Required]
        public int Port { get; set; }

        [Required]
        public string Username { get; set; }

        [Display(Name = "Use SSH")]
        public bool UseSsh { get; set; }

        [Display(Name = "Use SSH Key")]
        public bool UseSshKey { get; set; }

        [Display(Name = "SSH Server")]
        public string SshServer { get; set; }

        [Display(Name = "SSH Port")]
        public int? SshPort { get; set; }

        [Display(Name = "SSH Username")]
        public string SshUsername { get; set; }

        public int? SshKeyFileID { get; set; }

        public virtual SshKeyFile SshKeyFile { get; set; }

        /// <summary>
        /// The SSH server's host key fingerprint trusted for this connection ("SHA256:" + unpadded
        /// base64), recorded on the first successful tunnel (trust on first use). Null until then,
        /// or after a user resets it. A tunnel whose server presents a different key is refused.
        /// </summary>
        [Display(Name = "SSH Host Key Fingerprint")]
        public string SshHostKeyFingerprint { get; set; }

        [Required]
        [Display(Name = "Database Name")]
        public string DatabaseName { get; set; }

        [DataType(DataType.MultilineText)]
        public string Description { get; set; }

        public DateTime CreatedOn { get; set; }

        public virtual IEnumerable<Query> Queries { get; set; }
    }
}