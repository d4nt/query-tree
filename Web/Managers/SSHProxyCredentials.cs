using MySql.Data.MySqlClient;
using QueryTree.Models;
using Renci.SshNet;
using Renci.SshNet.Common;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using QueryTree.Enums;

namespace QueryTree.Managers
{
    public class SshProxyCredentials
    {
        public readonly string Username;
        public readonly string Password;
        public readonly PrivateKeyFile PrivateKeyFile;
        public readonly bool UseSshKey;

        /// <summary>
        /// Identifies who these credentials sign in as (user + password or key, hashed): an open
        /// tunnel is only shared with requests whose credentials have the same identity, so a
        /// wrong password or another key never rides on someone else's SSH session.
        /// </summary>
        public readonly string Identity;
        private IPasswordManager _passwordManager;

        public SshProxyCredentials(IPasswordManager passwordManager, string username, string password)
        {
            _passwordManager = passwordManager;
            Username = username;
            UseSshKey = false;
            Password = password;
            Identity = IdentityOf(Username, "password", Password);
        }

        public SshProxyCredentials(IPasswordManager passwordManager, string username, SshKeyFile sshKeyFile)
        {
            _passwordManager = passwordManager;

            this.Username = username;
            this.UseSshKey = true;

            this.PrivateKeyFile = null;
            string data = null;
            if (sshKeyFile != null)
            {
                data = _passwordManager.GetSecret(SecretKeys.SshKeyFile(sshKeyFile.Id));
                if (data != null)
                {
                    this.PrivateKeyFile = new PrivateKeyFile(new MemoryStream(Convert.FromBase64String(data)));
                }
            }
            Identity = IdentityOf(Username, "key", data);
        }


        public SshProxyCredentials(IPasswordManager passwordManager, DatabaseConnection connection)
        {
            _passwordManager = passwordManager;
            Username = connection.SshUsername;
            UseSshKey = connection.UseSshKey;
            if (connection.UseSsh)
            {
                this.PrivateKeyFile = null;
                if (connection.UseSshKey)
                {
                    // Only the key file's id is needed (the key itself is a stored secret), so this
                    // works whether or not the caller loaded the SshKeyFile navigation property.
                    var keyFileId = connection.SshKeyFile?.Id ?? connection.SshKeyFileID;
                    string data = null;
                    if (keyFileId != null)
                    {
                        data = _passwordManager.GetSecret(SecretKeys.SshKeyFile(keyFileId.Value));
                        if (data != null)
                        {
                            this.PrivateKeyFile = new PrivateKeyFile(new MemoryStream(Convert.FromBase64String(data)));
                        }
                    }
                    Identity = IdentityOf(Username, "key", data);
                }
                else
                {
                    UseSshKey = false;

                    Password = _passwordManager.GetSecret(SecretKeys.SshPassword(connection.DatabaseConnectionID));
                    Identity = IdentityOf(Username, "password", Password);
                }
            }
        }

        private static string IdentityOf(string username, string kind, string secret)
        {
            var text = string.Join("\0", kind, username ?? "", secret ?? "");
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(text)));
        }
    }    
}
