using System.IO;
using System.Net.Http;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Grpc.Net.Client;
using Laser.V1;
using oovv_ads_control.Config;

namespace oovv_ads_control.Services.LaserProcessing
{
    /// <summary>只提供 mTLS 通道和 RPC；不写 PLC，不设置订阅的短总 deadline。</summary>
    public sealed class LaserGrpcClient : IDisposable
    {
        private readonly X509Certificate2 _ca;
        private readonly X509Certificate2 _identity;
        private readonly HttpClient _http;
        private readonly GrpcChannel _channel;

        public LaserClientOptions Options { get; }
        public LaserProcess.LaserProcessClient Stub { get; }
        public DateTime UnaryDeadline => DateTime.UtcNow.AddSeconds(Options.UnaryTimeoutSeconds);

        public LaserGrpcClient(LaserClientOptions options)
        {
            if (!Uri.TryCreate(options.Endpoint, UriKind.Absolute, out var endpoint) || endpoint.Scheme != "https"
                || !string.IsNullOrEmpty(endpoint.UserInfo) || endpoint.AbsolutePath != "/"
                || !string.IsNullOrEmpty(endpoint.Query) || !string.IsNullOrEmpty(endpoint.Fragment))
                throw new InvalidOperationException("Endpoint 必须是无路径和凭据的 https://主机:端口。");
            if (string.IsNullOrWhiteSpace(options.CaCertificatePath)
                || string.IsNullOrWhiteSpace(options.ClientCertificatePath)
                || string.IsNullOrWhiteSpace(options.ClientPrivateKeyPath))
                throw new InvalidOperationException($"请在 {LaserClientOptions.FilePath} 配置 CA、客户端证书和私钥路径。");
            Options = options;
            _ca = X509Certificate2.CreateFromPem(File.ReadAllText(options.CaCertificatePath));
            try
            {
                using var pem = X509Certificate2.CreateFromPemFile(options.ClientCertificatePath, options.ClientPrivateKeyPath);
                // Windows Schannel 对 PEM 创建的临时密钥支持不同，重新导入 PFX 取得可用于客户端认证的身份。
                _identity = new X509Certificate2(pem.Export(X509ContentType.Pkcs12));
                try
                {
                    var handler = new SocketsHttpHandler
                    {
                        KeepAlivePingDelay = TimeSpan.FromSeconds(60),
                        KeepAlivePingTimeout = TimeSpan.FromSeconds(20),
                        KeepAlivePingPolicy = HttpKeepAlivePingPolicy.WithActiveRequests,
                        SslOptions = new SslClientAuthenticationOptions
                        {
                            EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                            ClientCertificates = new X509CertificateCollection { _identity },
                            CertificateRevocationCheckMode = options.CheckCertificateRevocation
                                ? X509RevocationMode.Online : X509RevocationMode.NoCheck,
                            RemoteCertificateValidationCallback = (_, certificate, suppliedChain, errors) =>
                            {
                                // 系统不信任专用 CA 时只重建信任链；主机名不匹配等错误仍须拒绝。
                                if (certificate == null || (errors & ~SslPolicyErrors.RemoteCertificateChainErrors) != SslPolicyErrors.None)
                                    return false;
                                using var leaf = new X509Certificate2(certificate);
                                using var chain = new X509Chain();
                                chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
                                chain.ChainPolicy.CustomTrustStore.Add(_ca);
                                if (suppliedChain != null)
                                {
                                    foreach (var element in suppliedChain.ChainElements.Cast<X509ChainElement>().Skip(1))
                                        chain.ChainPolicy.ExtraStore.Add(element.Certificate);
                                }
                                chain.ChainPolicy.RevocationMode = options.CheckCertificateRevocation
                                    ? X509RevocationMode.Online : X509RevocationMode.NoCheck;
                                chain.ChainPolicy.ApplicationPolicy.Add(new Oid("1.3.6.1.5.5.7.3.1"));
                                return chain.Build(leaf);
                            }
                        }
                    };
                    _http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
                    try
                    {
                        _channel = GrpcChannel.ForAddress(endpoint, new GrpcChannelOptions
                        {
                            HttpClient = _http,
                            MaxReceiveMessageSize = EngravingRequestBuilder.MaxMessageBytes,
                            MaxSendMessageSize = EngravingRequestBuilder.MaxMessageBytes
                        });
                        Stub = new LaserProcess.LaserProcessClient(_channel);
                    }
                    catch
                    {
                        _http.Dispose();
                        throw;
                    }
                }
                catch
                {
                    _identity.Dispose();
                    throw;
                }
            }
            catch
            {
                _ca.Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            _channel.Dispose();
            _http.Dispose();
            _identity.Dispose();
            _ca.Dispose();
        }
    }
}
