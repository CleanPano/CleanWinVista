using System.Security.Cryptography;

// Assinatura das atualizações do CleanWinVista (ECDSA P-256 + SHA-256, assinatura IEEE P1363 em base64).
//
//   dotnet run --project tools/UpdateSigner -- keygen <pasta-segura>
//       cria update-key.private (NUNCA vai para o repositório) e update-key.pub (vai em src/NovaTaskbar.App/).
//   dotnet run --project tools/UpdateSigner -- sign <instalador.exe> <update-key.private>
//       cria <instalador.exe>.sig; suba os dois arquivos no release do GitHub.
//   dotnet run --project tools/UpdateSigner -- verify <instalador.exe> <update-key.pub>

static int Usage()
{
    Console.Error.WriteLine("uso: keygen <pasta> | sign <arquivo> <chave-privada> | verify <arquivo> <chave-publica>");
    return 2;
}

if (args.Length < 2) return Usage();
switch (args[0])
{
    case "keygen":
    {
        Directory.CreateDirectory(args[1]);
        string priv = Path.Combine(args[1], "update-key.private"), pub = Path.Combine(args[1], "update-key.pub");
        if (File.Exists(priv)) { Console.Error.WriteLine($"Já existe {priv}; não vou sobrescrever."); return 1; }
        using var ec = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        File.WriteAllText(priv, Convert.ToBase64String(ec.ExportPkcs8PrivateKey()));
        File.WriteAllText(pub, Convert.ToBase64String(ec.ExportSubjectPublicKeyInfo()));
        Console.WriteLine($"Chave privada: {priv}  (guarde fora do repositório)");
        Console.WriteLine($"Chave pública: {pub}  (copie para src/NovaTaskbar.App/update-key.pub)");
        return 0;
    }
    case "sign" when args.Length >= 3:
    {
        using var ec = ECDsa.Create();
        ec.ImportPkcs8PrivateKey(Convert.FromBase64String(File.ReadAllText(args[2]).Trim()), out _);
        using var f = File.OpenRead(args[1]);
        var sig = ec.SignData(f, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        File.WriteAllText(args[1] + ".sig", Convert.ToBase64String(sig));
        Console.WriteLine($"Assinado: {args[1]}.sig");
        return 0;
    }
    case "verify" when args.Length >= 3:
    {
        using var ec = ECDsa.Create();
        ec.ImportSubjectPublicKeyInfo(Convert.FromBase64String(File.ReadAllText(args[2]).Trim()), out _);
        using var f = File.OpenRead(args[1]);
        bool ok = ec.VerifyData(f, Convert.FromBase64String(File.ReadAllText(args[1] + ".sig").Trim()), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        Console.WriteLine(ok ? "Assinatura OK" : "Assinatura NÃO confere");
        return ok ? 0 : 1;
    }
    default: return Usage();
}
