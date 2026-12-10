using System;
using System.IO;

namespace Erapkey.Core.Services
{
    /// <summary>SSH key files picked by the user: the <c>.ssh</c> folder, size limits and key pairs.</summary>
    public static class SshKeyFiles
    {
        // Real key files are a few kilobytes; anything much larger is not a key.
        public const long MaxSize = 64 * 1024;

        /// <summary>File name patterns of the open dialog.</summary>
        public static readonly string[] Patterns = ["id_*", "*.pem", "*.key", "*.pub"];

        /// <summary>The user's <c>.ssh</c> folder, or null when there is none.</summary>
        public static string SshDirectory
        {
            get
            {
                var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh");
                return Directory.Exists(path) ? path : null;
            }
        }

        /// <exception cref="InvalidDataException">The file is too large to be an SSH key.</exception>
        public static string Read(string path)
        {
            if (new FileInfo(path).Length > MaxSize)
                throw new InvalidDataException("The file is too large to be an SSH key.");
            return File.ReadAllText(path);
        }

        /// <summary>
        /// Reads a key the user picked, with the other half of the pair from the file next to it: <c>id_x.pub</c> for
        /// <c>id_x</c> and back. Returns false when the file holds no key. <paramref name="name"/> is the key file name
        /// without <c>.pub</c>, for an entry that has no name yet. The private key comes normalized.
        /// </summary>
        /// <exception cref="InvalidDataException">A file is too large to be an SSH key.</exception>
        public static bool TryReadKeyPair(string path, out string privateKey, out string publicKey, out string name)
        {
            privateKey = publicKey = null;
            var isPublicFile = path.EndsWith(".pub", StringComparison.OrdinalIgnoreCase);
            var keyPath = isPublicFile ? path[..^4] : path;
            name = Path.GetFileName(keyPath);
            var text = Read(path);
            if (SshKeys.TryParsePublicKey(text, out _, out _, out _))
            {
                // A public key was picked: take the private key from the file next to it, if there is one.
                publicKey = text.Trim();
                if (isPublicFile && File.Exists(keyPath))
                    privateKey = Read(keyPath);
            }
            else if (text.Contains("PRIVATE KEY-----", StringComparison.Ordinal))
            {
                privateKey = text;
                var publicPath = path + ".pub";
                if (File.Exists(publicPath) && Read(publicPath) is var publicText &&
                    SshKeys.TryParsePublicKey(publicText, out _, out _, out _))
                    publicKey = publicText.Trim();
            }
            else
            {
                return false;
            }

            if (privateKey != null)
                privateKey = SshKeys.NormalizePrivateKey(privateKey);
            return true;
        }
    }
}
