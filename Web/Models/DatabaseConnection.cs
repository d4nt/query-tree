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

        /// <summary>
        /// Snowflake only: the account identifier (<c>orgname-accountname</c>, or a legacy locator
        /// such as <c>xy12345.us-east-2.aws</c>). Snowflake has no host/port: <see cref="Server"/>
        /// holds <c>&lt;account&gt;.snowflakecomputing.com</c> and <see cref="Port"/> 443, for display.
        /// </summary>
        public string Account { get; set; }

        /// <summary>Snowflake only: the virtual warehouse queries run on.</summary>
        public string Warehouse { get; set; }

        /// <summary>Snowflake only: the session's schema (tables in it are listed without a schema prefix).</summary>
        [Display(Name = "Schema")]
        public string SchemaName { get; set; }

        /// <summary>Snowflake only, optional: the role the session uses (null: the user's default role).</summary>
        public string Role { get; set; }

        /// <summary>
        /// How QueryTree signs in: a password (every type), or for Snowflake a key pair. The
        /// password, private key and passphrase are secrets in the <c>IPasswordManager</c>
        /// (<c>SecretKeys</c>), never columns here.
        /// </summary>
        [Display(Name = "Authentication")]
        public DatabaseAuthMethod AuthMethod { get; set; }

        [DataType(DataType.MultilineText)]
        public string Description { get; set; }

        public DateTime CreatedOn { get; set; }

        public virtual IEnumerable<Query> Queries { get; set; }
    }
}