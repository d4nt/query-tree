using System.Collections.Generic;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using QueryTree.Enums;
using QueryTree.Managers;
using QueryTree.Models;
using Renci.SshNet;

namespace QueryTree.Api
{
    /// <summary>
    /// Per-user SSH private key files (key-based SSH tunnel auth).
    /// The key bytes are stored encrypted via the password manager; the DB row only
    /// keeps metadata.
    /// </summary>
    [Tags("SSH keys")]
    public sealed class ApiV1SshKeyController : ApiV1Controller
    {
        private readonly IPasswordManager _passwords;

        public ApiV1SshKeyController(
            ApplicationDbContext dbContext,
            UserManager<ApplicationUser> userManager,
            IPasswordManager passwordManager)
            : base(dbContext, userManager)
        {
            _passwords = passwordManager;
        }

        /// <summary>SSH key files the current user has uploaded.</summary>
        [HttpGet("/api/v1/ssh-keys")]
        [ProducesResponseType<List<SshKeyDto>>(StatusCodes.Status200OK)]
        public IActionResult List()
        {
            var user = Me;

            var keys = Db.SshKeyFiles
                .Where(k => k.CreatedBy.Id == user.Id)
                .OrderByDescending(k => k.CreatedOn)
                .Select(k => new SshKeyDto(k.Id, k.Filename, k.CreatedOn))
                .ToList();

            return Ok(keys);
        }

        /// <summary>
        /// Upload an SSH private key file (multipart form field "file").
        /// The file is validated with SSH.NET before it is stored; invalid
        /// files are rejected with a 400 validation error.
        /// </summary>
        [HttpPost("/api/v1/ssh-keys")]
        [ProducesResponseType<SshKeyCreatedDto>(StatusCodes.Status201Created)]
        [ApiFileUpload("file")]
        public async Task<IActionResult> Upload()
        {
            var user = Me;

            // Request.Form throws on a non-form body (e.g. JSON): that's the caller's mistake, not a 500.
            IFormFile? file = Request.HasFormContentType ? Request.Form.Files.FirstOrDefault() : null;
            if (file == null)
            {
                return Validation("a file is required (multipart form field \"file\").", "file");
            }

            byte[] data;
            using (var stream = file.OpenReadStream())
            using (var target = new MemoryStream())
            {
                await stream.CopyToAsync(target);
                data = target.ToArray();
            }

            if (IsValidSshKey(data) == false)
            {
                return Validation("The file uploaded was not a valid SSH private key file.", "file");
            }

            var keyFile = new SshKeyFile
            {
                Filename = file.FileName,
                ContentType = file.ContentType,
                CreatedOn = DateTime.Now,
                CreatedBy = user
            };

            Db.SshKeyFiles.Add(keyFile);
            Db.SaveChanges();

            _passwords.SetSecret(SecretKeys.SshKeyFile(keyFile.Id), Convert.ToBase64String(data));

            return CreatedAtAction(nameof(List), new { }, new SshKeyCreatedDto(keyFile.Id, keyFile.Filename));
        }

        private static bool IsValidSshKey(byte[] data)
        {
            try
            {
                var p = new PrivateKeyFile(new MemoryStream(data));
                return p != null;
            }
            catch
            {
                return false;
            }
        }
    }
}
