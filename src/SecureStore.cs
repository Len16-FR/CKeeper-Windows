// CKeeper - stockage chiffré de l'historique
//
// Format du fichier historique.ckdb (version 3) :
//   "CKDB" | 3 | KeyId (16) | len + clé maître enveloppée DPAPI | len + clé maître enveloppée « récupération » (0 si absente)
//   | IV (16) | len + AES-256-CBC(Deflate(données)) | HMAC-SHA256 de tout ce qui précède (32)
//
// - La clé maître (voir KeyRing.cs) chiffre et authentifie le fichier (encrypt-then-MAC, comparaison en temps constant).
// - L'en-tête (dont les deux enveloppes) est couvert par le HMAC : il ne peut pas être modifié sans détection.
// - Nouvel IV à chaque écriture ; écriture atomique (fichier temporaire + remplacement, avec nouvelles tentatives :
//   l'historique existant n'est jamais supprimé avant d'être remplacé).
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace CKeeper
{
    /// <summary>La clé Windows (DPAPI) ne fonctionne plus : une clé de récupération est nécessaire.</summary>
    internal sealed class RecoveryNeededException : Exception
    {
        public readonly KeyRing Ring;
        public RecoveryNeededException(KeyRing ring)
            : base("la clé Windows de l'historique n'est plus utilisable sur cette session") { Ring = ring; }
    }

    internal static class SecureStore
    {
        private static readonly byte[] Magic = new byte[] { (byte)'C', (byte)'K', (byte)'D', (byte)'B' };
        private const byte FormatVersion = 3;
        private const int TagLength = 32;

        public static void Save(string path, List<ClipItem> items, KeyRing ring)
        {
            byte[] plain = Serialize(items);
            byte[] master = ring.UnlockWithWindows();
            byte[] encKey = new byte[32];
            byte[] macKey = new byte[32];
            try
            {
                Buffer.BlockCopy(master, 0, encKey, 0, 32);
                Buffer.BlockCopy(master, 32, macKey, 0, 32);
                byte[] iv = KeyRing.Random(16);
                byte[] ct;
                using (AesCryptoServiceProvider aes = NewAes(encKey, iv))
                using (ICryptoTransform enc = aes.CreateEncryptor())
                    ct = enc.TransformFinalBlock(plain, 0, plain.Length);

                byte[] recovery = ring.Recovery ?? new byte[0];
                byte[] body;
                using (MemoryStream ms = new MemoryStream())
                {
                    BinaryWriter w = new BinaryWriter(ms);
                    w.Write(Magic);
                    w.Write(FormatVersion);
                    w.Write(ring.KeyId);
                    w.Write(ring.Dpapi.Length);
                    w.Write(ring.Dpapi);
                    w.Write(recovery.Length);
                    w.Write(recovery);
                    w.Write(iv);
                    w.Write(ct.Length);
                    w.Write(ct);
                    w.Flush();
                    body = ms.ToArray();
                }
                byte[] tag;
                using (HMACSHA256 h = new HMACSHA256(macKey)) tag = h.ComputeHash(body);

                byte[] file = new byte[body.Length + TagLength];
                Buffer.BlockCopy(body, 0, file, 0, body.Length);
                Buffer.BlockCopy(tag, 0, file, body.Length, TagLength);
                WriteAtomic(path, file);
            }
            finally
            {
                Array.Clear(master, 0, master.Length);
                Array.Clear(encKey, 0, encKey.Length);
                Array.Clear(macKey, 0, macKey.Length);
                Array.Clear(plain, 0, plain.Length);
            }
        }

        /// <summary>Lit uniquement l'en-tête (clés) d'un historique.</summary>
        public static KeyRing ReadRing(string path)
        {
            byte[] iv, ct;
            return ParseHeader(File.ReadAllBytes(path), out iv, out ct);
        }

        /// <summary>
        /// Déchiffre l'historique. Sans code : déverrouillage Windows (DPAPI), sinon RecoveryNeededException.
        /// Avec code : déverrouillage par la clé de récupération, puis la clé est ré-enveloppée pour la session courante
        /// (ring.Dpapi mis à jour : l'appelant doit ré-enregistrer).
        /// </summary>
        public static List<ClipItem> Load(string path, string recoveryCode, out KeyRing ring)
        {
            byte[] all = File.ReadAllBytes(path);
            byte[] iv, ct;
            ring = ParseHeader(all, out iv, out ct);

            byte[] master;
            if (recoveryCode == null)
            {
                try { master = ring.UnlockWithWindows(); }
                catch (CryptographicException)
                {
                    if (ring.HasRecovery) throw new RecoveryNeededException(ring);
                    throw new CryptographicException(
                        "la clé Windows de l'historique n'est plus utilisable et aucune clé de récupération n'avait été créée");
                }
            }
            else
            {
                master = ring.UnlockWithRecovery(recoveryCode);
            }

            byte[] encKey = new byte[32];
            byte[] macKey = new byte[32];
            byte[] plain = null;
            try
            {
                Buffer.BlockCopy(master, 0, encKey, 0, 32);
                Buffer.BlockCopy(master, 32, macKey, 0, 32);
                byte[] actual;
                using (HMACSHA256 h = new HMACSHA256(macKey)) actual = h.ComputeHash(all, 0, all.Length - TagLength);
                int diff = 0;
                for (int i = 0; i < TagLength; i++) diff |= actual[i] ^ all[all.Length - TagLength + i];
                if (diff != 0) throw new CryptographicException("contrôle d'intégrité échoué (fichier modifié ou corrompu)");

                using (AesCryptoServiceProvider aes = NewAes(encKey, iv))
                using (ICryptoTransform dec = aes.CreateDecryptor())
                    plain = dec.TransformFinalBlock(ct, 0, ct.Length);

                List<ClipItem> items = Deserialize(plain);
                if (recoveryCode != null)
                {
                    // Clé ré-enveloppée pour la session courante après une récupération.
                    ring.RewrapForWindows(master);
                    ring.Keep(master);
                    ring.NeedsSave = true;
                }
                return items;
            }
            finally
            {
                Array.Clear(master, 0, master.Length);
                Array.Clear(encKey, 0, encKey.Length);
                Array.Clear(macKey, 0, macKey.Length);
                if (plain != null) Array.Clear(plain, 0, plain.Length);
            }
        }

        private static KeyRing ParseHeader(byte[] all, out byte[] iv, out byte[] ct)
        {
            if (all.Length < 4 + 1 + 16 + 4 + 4 + 16 + 4 + TagLength) throw new InvalidDataException("fichier tronqué");
            using (MemoryStream ms = new MemoryStream(all, 0, all.Length - TagLength))
            using (BinaryReader r = new BinaryReader(ms))
            {
                byte[] magic = r.ReadBytes(4);
                for (int i = 0; i < 4; i++)
                    if (magic[i] != Magic[i]) throw new InvalidDataException("ce fichier n'est pas un historique CKeeper");
                byte version = r.ReadByte();
                KeyRing ring = new KeyRing();
                if (version != FormatVersion) throw new InvalidDataException("version de fichier non prise en charge");
                ring.KeyId = r.ReadBytes(16);
                int dl = r.ReadInt32();
                if (dl <= 0 || dl > 8192) throw new InvalidDataException("en-tête invalide");
                ring.Dpapi = r.ReadBytes(dl);
                int rl = r.ReadInt32();
                if (rl < 0 || rl > 8192) throw new InvalidDataException("en-tête invalide");
                ring.Recovery = rl > 0 ? r.ReadBytes(rl) : null;
                iv = r.ReadBytes(16);
                int cl = r.ReadInt32();
                if (ring.KeyId.Length != 16 || ring.Dpapi.Length != dl || (rl > 0 && ring.Recovery.Length != rl) ||
                    iv.Length != 16 || cl < 16 || cl != ms.Length - ms.Position)
                    throw new InvalidDataException("en-tête invalide");
                ct = r.ReadBytes(cl);
                return ring;
            }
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

        private static byte[] Serialize(List<ClipItem> items)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                using (DeflateStream z = new DeflateStream(ms, CompressionMode.Compress, true))
                using (BinaryWriter w = new BinaryWriter(z, Encoding.UTF8))
                {
                    w.Write(items.Count);
                    foreach (ClipItem it in items)
                    {
                        w.Write((byte)it.Kind);
                        w.Write(it.Pinned);
                        w.Write(it.Created.ToBinary());
                        w.Write(it.Text ?? "");
                        w.Write(it.Source ?? "");
                        w.Write(it.Hash ?? "");
                        if (it.ImageData != null && it.ImageData.Length > 0)
                        {
                            w.Write(it.ImageData.Length);
                            w.Write(it.ImageData);
                        }
                        else
                        {
                            w.Write(0);
                        }
                    }
                }
                return ms.ToArray();
            }
        }

        private static List<ClipItem> Deserialize(byte[] data)
        {
            List<ClipItem> list = new List<ClipItem>();
            using (MemoryStream ms = new MemoryStream(data))
            using (DeflateStream z = new DeflateStream(ms, CompressionMode.Decompress))
            using (BinaryReader r = new BinaryReader(z, Encoding.UTF8))
            {
                int count = r.ReadInt32();
                if (count < 0 || count > 100000) throw new InvalidDataException("contenu invalide");
                for (int i = 0; i < count; i++)
                {
                    ClipItem it = new ClipItem();
                    it.Kind = (ClipKind)r.ReadByte();
                    it.Pinned = r.ReadBoolean();
                    it.Created = DateTime.FromBinary(r.ReadInt64());
                    it.Text = r.ReadString();
                    it.Source = r.ReadString();
                    it.Hash = r.ReadString();
                    int n = r.ReadInt32();
                    if (n < 0 || n > 512 * 1024 * 1024) throw new InvalidDataException("contenu invalide");
                    if (n > 0) it.ImageData = r.ReadBytes(n);
                    if (it.Hash.Length == 0) it.ComputeHash();
                    list.Add(it);
                }
            }
            return list;
        }

        private static void WriteAtomic(string path, byte[] data)
        {
            string tmp = path + ".tmp";
            using (FileStream fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(data, 0, data.Length);
                fs.Flush(true);
            }
            // Le fichier peut être brièvement verrouillé (antivirus, indexation, sauvegarde…) : on réessaie.
            // En cas d'échec persistant, l'ancien historique reste intact et l'exception remonte
            // (l'enregistrement sera retenté à la prochaine modification).
            const int Attempts = 5;
            for (int i = 1; ; i++)
            {
                try
                {
                    if (File.Exists(path)) File.Replace(tmp, path, null);
                    else File.Move(tmp, path);
                    return;
                }
                catch (Exception ex)
                {
                    if (!(ex is IOException || ex is UnauthorizedAccessException) || i >= Attempts)
                    {
                        try { File.Delete(tmp); } catch (Exception) { }
                        throw;
                    }
                }
                System.Threading.Thread.Sleep(20 * i);   // 20, 40, 60, 80 ms : 200 ms au pire
            }
        }

        private static bool FixedTimeEquals(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
            return diff == 0;
        }
    }
}
