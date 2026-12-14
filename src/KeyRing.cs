// CKeeper - gestion de la clé de l'historique et de la clé de récupération
//
// Principe (comparable à BitLocker) :
//   - Une clé maître de 512 bits (256 AES + 256 HMAC) est générée UNE fois, à la création de l'historique.
//   - Elle est stockée dans l'en-tête du fichier sous deux « enveloppes » indépendantes :
//       1. DPAPI (compte Windows) : déverrouillage automatique au quotidien ;
//       2. clé de récupération (optionnelle) : 256 bits aléatoires affichés une seule fois à l'utilisateur,
//          à conserver hors du poste (gestionnaire de mots de passe, coffre…).
//   - Si DPAPI ne fonctionne plus (profil recréé, nouveau poste, réinitialisation du mot de passe d'un compte local…),
//     la clé de récupération déverrouille la clé maître, qui est ré-enveloppée pour la nouvelle session : rien n'est perdu.
//   - DPAPI n'est sollicité qu'UNE fois, au démarrage. La clé maître reste ensuite en mémoire, chiffrée par
//     ProtectedMemory (CryptProtectMemory, portée processus) : elle n'est en clair que le temps d'un enregistrement,
//     puis effacée.
using System;
using System.Security.Cryptography;
using System.Text;

namespace CKeeper
{
    internal sealed class KeyRing
    {
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("CKeeper/ckdb/v3");
        private const string RecoveryEncLabel = "CKeeper recovery enc";
        private const string RecoveryMacLabel = "CKeeper recovery mac";
        private const byte WrapVersion = 2;
        private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ"; // base32 Crockford (sans I, L, O, U)
        private const int RkLength = 32;
        private const int RkCheck = 2;

        public byte[] KeyId;      // 16 octets aléatoires, identifie la clé (affiché pour retrouver la bonne clé de récupération)
        public byte[] Dpapi;      // clé maître protégée par DPAPI
        public byte[] Recovery;   // clé maître protégée par la clé de récupération (null si non créée)
        public bool NeedsSave;    // l'en-tête doit être réécrit (clé ré-enveloppée après une récupération)
        private byte[] sealedMaster; // clé maître chiffrée par ProtectedMemory (null tant qu'elle n'a pas été déverrouillée)

        public bool HasRecovery
        {
            get { return Recovery != null && Recovery.Length > 0 && Recovery[0] == WrapVersion; }
        }

        public string ShortId
        {
            get { return BitConverter.ToString(KeyId, 0, 4).Replace("-", ""); }
        }

        public static KeyRing CreateNew()
        {
            KeyRing r = new KeyRing();
            r.KeyId = Random(16);
            byte[] master = Random(64);
            try
            {
                r.Dpapi = ProtectedData.Protect(master, Entropy, DataProtectionScope.CurrentUser);
                r.Keep(master);
            }
            finally { Array.Clear(master, 0, master.Length); }
            return r;
        }

        /// <summary>
        /// Renvoie une copie de la clé maître (64 octets). L'appelant DOIT l'effacer (Array.Clear) après usage.
        /// Seul le premier appel sollicite DPAPI ; les suivants déchiffrent la copie gardée par ProtectedMemory.
        /// </summary>
        public byte[] UnlockWithWindows()
        {
            if (sealedMaster != null)
            {
                byte[] copy = (byte[])sealedMaster.Clone();
                ProtectedMemory.Unprotect(copy, MemoryProtectionScope.SameProcess);
                return copy;
            }
            byte[] k = ProtectedData.Unprotect(Dpapi, Entropy, DataProtectionScope.CurrentUser);
            if (k.Length != 64) { Array.Clear(k, 0, k.Length); throw new CryptographicException("clé invalide"); }
            Keep(k);
            return k;
        }

        /// <summary>Garde en mémoire une copie de la clé maître, chiffrée par ProtectedMemory (64 octets : multiple de 16).</summary>
        public void Keep(byte[] master)
        {
            byte[] copy = (byte[])master.Clone();
            ProtectedMemory.Protect(copy, MemoryProtectionScope.SameProcess);
            sealedMaster = copy;
        }

        /// <summary>Ré-enveloppe la clé maître pour la session Windows courante (après une récupération).</summary>
        public void RewrapForWindows(byte[] master)
        {
            Dpapi = ProtectedData.Protect(master, Entropy, DataProtectionScope.CurrentUser);
        }

        /// <summary>Crée (ou remplace) la clé de récupération. Renvoie le code à montrer UNE fois à l'utilisateur.</summary>
        public string CreateRecovery()
        {
            byte[] master = UnlockWithWindows();
            byte[] rk = Random(RkLength);
            try
            {
                Recovery = Wrap(master, rk, KeyId);
                return Format(rk);
            }
            finally
            {
                Array.Clear(master, 0, master.Length);
                Array.Clear(rk, 0, rk.Length);
            }
        }

        public void RemoveRecovery() { Recovery = null; }

        /// <summary>Déverrouille la clé maître avec un code de récupération saisi. Lève une exception si invalide.</summary>
        public byte[] UnlockWithRecovery(string code)
        {
            if (!HasRecovery) throw new CryptographicException("aucune clé de récupération n'est associée à cet historique");
            byte[] rk = Parse(code);
            try { return Unwrap(Recovery, rk, KeyId); }
            finally { Array.Clear(rk, 0, rk.Length); }
        }

        // ------------------------------------------------------------------ enveloppe « récupération »
        // [1 version][16 IV][80 AES-256-CBC(clé maître)][32 HMAC-SHA256(keyId | version | IV | chiffré)]

        private static byte[] Wrap(byte[] master, byte[] rk, byte[] keyId)
        {
            byte[] encKey = Derive(rk, RecoveryEncLabel);
            byte[] macKey = Derive(rk, RecoveryMacLabel);
            try
            {
                byte[] iv = Random(16);
                byte[] ct;
                using (AesCryptoServiceProvider aes = NewAes(encKey, iv))
                using (ICryptoTransform t = aes.CreateEncryptor())
                    ct = t.TransformFinalBlock(master, 0, master.Length);
                byte[] blob = new byte[1 + 16 + ct.Length + 32];
                blob[0] = WrapVersion;
                Buffer.BlockCopy(iv, 0, blob, 1, 16);
                Buffer.BlockCopy(ct, 0, blob, 17, ct.Length);
                byte[] tag = Mac(macKey, keyId, blob, blob.Length - 32);
                Buffer.BlockCopy(tag, 0, blob, blob.Length - 32, 32);
                return blob;
            }
            finally
            {
                Array.Clear(encKey, 0, encKey.Length);
                Array.Clear(macKey, 0, macKey.Length);
            }
        }

        private static byte[] Unwrap(byte[] blob, byte[] rk, byte[] keyId)
        {
            if (blob.Length < 1 + 16 + 16 + 32) throw new CryptographicException("enveloppe de récupération invalide");
            if (blob[0] != WrapVersion) throw new CryptographicException("enveloppe de récupération invalide");
            byte[] encKey = Derive(rk, RecoveryEncLabel);
            byte[] macKey = Derive(rk, RecoveryMacLabel);
            try
            {
                byte[] tag = Mac(macKey, keyId, blob, blob.Length - 32);
                int diff = 0;
                for (int i = 0; i < 32; i++) diff |= tag[i] ^ blob[blob.Length - 32 + i];
                if (diff != 0) throw new CryptographicException("clé de récupération incorrecte pour cet historique");
                byte[] iv = new byte[16];
                Buffer.BlockCopy(blob, 1, iv, 0, 16);
                byte[] master;
                using (AesCryptoServiceProvider aes = NewAes(encKey, iv))
                using (ICryptoTransform t = aes.CreateDecryptor())
                    master = t.TransformFinalBlock(blob, 17, blob.Length - 17 - 32);
                if (master.Length != 64) throw new CryptographicException("clé invalide");
                return master;
            }
            finally
            {
                Array.Clear(encKey, 0, encKey.Length);
                Array.Clear(macKey, 0, macKey.Length);
            }
        }

        private static byte[] Mac(byte[] key, byte[] keyId, byte[] data, int len)
        {
            using (HMACSHA256 h = new HMACSHA256(key))
            {
                h.TransformBlock(keyId, 0, keyId.Length, null, 0);
                h.TransformFinalBlock(data, 0, len);
                return h.Hash;
            }
        }

        private static byte[] Derive(byte[] rk, string label)
        {
            using (HMACSHA256 h = new HMACSHA256(rk)) return h.ComputeHash(Encoding.UTF8.GetBytes(label));
        }

        private static AesCryptoServiceProvider NewAes(byte[] key, byte[] iv)
        {
            AesCryptoServiceProvider aes = new AesCryptoServiceProvider();
            aes.KeySize = 256;
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.PKCS7;
            aes.Key = key;
            aes.IV = iv;
            return aes;
        }

        public static byte[] Random(int n)
        {
            byte[] b = new byte[n];
            using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider()) rng.GetBytes(b);
            return b;
        }

        // ------------------------------------------------------------------ format lisible du code
        // 32 octets + 2 octets de contrôle (SHA-256) = 272 bits -> 55 caractères base32, en 11 groupes de 5.

        private static string Format(byte[] rk)
        {
            byte[] full = new byte[RkLength + RkCheck];
            Buffer.BlockCopy(rk, 0, full, 0, RkLength);
            using (SHA256 sha = SHA256.Create())
            {
                byte[] h = sha.ComputeHash(rk);
                full[RkLength] = h[0];
                full[RkLength + 1] = h[1];
            }
            StringBuilder sb = new StringBuilder();
            int buffer = 0, bits = 0, chars = 0;
            foreach (byte b in full)
            {
                buffer = (buffer << 8) | b;
                bits += 8;
                while (bits >= 5)
                {
                    bits -= 5;
                    Append(sb, Alphabet[(buffer >> bits) & 31], ref chars);
                }
            }
            if (bits > 0) Append(sb, Alphabet[(buffer << (5 - bits)) & 31], ref chars);
            Array.Clear(full, 0, full.Length);
            return sb.ToString();
        }

        private static void Append(StringBuilder sb, char c, ref int chars)
        {
            if (chars > 0 && chars % 5 == 0) sb.Append('-');
            sb.Append(c);
            chars++;
        }

        public static byte[] Parse(string code)
        {
            StringBuilder clean = new StringBuilder();
            foreach (char ch in (code ?? "").ToUpperInvariant())
            {
                char c = ch;
                if (c == '-' || char.IsWhiteSpace(c)) continue;
                if (c == 'O') c = '0';
                else if (c == 'I' || c == 'L') c = '1';
                if (Alphabet.IndexOf(c) < 0) throw new FormatException("caractère invalide : « " + ch + " »");
                clean.Append(c);
            }
            int expected = ((RkLength + RkCheck) * 8 + 4) / 5;
            if (clean.Length != expected)
                throw new FormatException("le code doit comporter " + expected + " caractères (" + clean.Length + " saisis)");

            byte[] full = new byte[RkLength + RkCheck];
            int buffer = 0, bits = 0, pos = 0;
            for (int i = 0; i < clean.Length && pos < full.Length; i++)
            {
                buffer = (buffer << 5) | Alphabet.IndexOf(clean[i]);
                bits += 5;
                if (bits >= 8)
                {
                    bits -= 8;
                    full[pos++] = (byte)((buffer >> bits) & 0xFF);
                }
            }
            byte[] rk = new byte[RkLength];
            Buffer.BlockCopy(full, 0, rk, 0, RkLength);
            using (SHA256 sha = SHA256.Create())
            {
                byte[] h = sha.ComputeHash(rk);
                if (h[0] != full[RkLength] || h[1] != full[RkLength + 1])
                {
                    Array.Clear(rk, 0, rk.Length);
                    throw new FormatException("code mal saisi (somme de contrôle incorrecte)");
                }
            }
            Array.Clear(full, 0, full.Length);
            return rk;
        }
    }
}
