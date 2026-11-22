// Auth token for MagicBlock's Private ER (TEE): sign a challenge with a local key (the session key),
// so reading and sending to the private rollup never needs a wallet popup.
// Same protocol as getAuthToken() in @magicblock-labs/ephemeral-rollups-sdk.
using System;
using System.Text;
using Cysharp.Threading.Tasks;
using Solana.Unity.Wallet;
using Solana.Unity.Wallet.Utilities;
using UnityEngine;
using UnityEngine.Networking;

namespace DeadDrop.Chain
{
    public static class TeeAuth
    {
        [Serializable] class Challenge { public string challenge; public string error; }
        [Serializable] class Login { public string pubkey; public string challenge; public string signature; }
        [Serializable] class Token { public string token; public string error; }

        public static async UniTask<string> GetToken(string rpc, Account signer)
        {
            var pk = signer.PublicKey.Key;
            using var req = UnityWebRequest.Get($"{rpc}/auth/challenge?pubkey={pk}");
            await req.SendWebRequest();
            if (req.result != UnityWebRequest.Result.Success) throw new Exception($"challenge: {req.error}");
            var ch = JsonUtility.FromJson<Challenge>(req.downloadHandler.text);
            if (string.IsNullOrEmpty(ch.challenge)) throw new Exception($"challenge: {ch.error}");
            var sig = signer.Sign(Encoding.UTF8.GetBytes(ch.challenge));
            var body = JsonUtility.ToJson(new Login { pubkey = pk, challenge = ch.challenge, signature = Encoders.Base58.EncodeData(sig) });
            using var post = new UnityWebRequest($"{rpc}/auth/login", "POST")
            {
                uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body)),
                downloadHandler = new DownloadHandlerBuffer(),
            };
            post.SetRequestHeader("Content-Type", "application/json");
            await post.SendWebRequest();
            var tok = JsonUtility.FromJson<Token>(post.downloadHandler.text);
            if (post.responseCode != 200 || string.IsNullOrEmpty(tok.token)) throw new Exception($"login: {post.responseCode} {tok.error}");
            return tok.token;
        }
    }
}
