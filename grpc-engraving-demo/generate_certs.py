"""生成仅用于本机 mTLS Demo 的 CA、服务端与客户端证书。"""

import argparse
from datetime import datetime, timedelta, timezone
import ipaddress
import os
from pathlib import Path
import sys

try:
    from cryptography import x509
    from cryptography.hazmat.primitives import hashes, serialization
    from cryptography.hazmat.primitives.asymmetric import rsa
    from cryptography.x509.oid import ExtendedKeyUsageOID, NameOID
except ImportError:
    raise SystemExit("缺少 cryptography，请先按 README 安装 requirements.txt。")


BASE_DIR = Path(__file__).resolve().parent


def _name(common_name):
    return x509.Name([x509.NameAttribute(NameOID.COMMON_NAME, common_name)])


def _new_key():
    return rsa.generate_private_key(public_exponent=65537, key_size=2048)


def _write_new(path, content, private=False):
    # 独占创建避免无意覆盖身份材料；POSIX 私钥创建时即限制权限。
    flags = os.O_WRONLY | os.O_CREAT | os.O_EXCL
    flags |= getattr(os, "O_BINARY", 0)
    descriptor = os.open(str(path), flags, 0o600 if private else 0o644)
    with os.fdopen(descriptor, "wb") as stream:
        stream.write(content)


def create_certificates(output_dir, server_name="localhost"):
    """在全新目录中生成证书；CA 私钥仅驻留内存，不落盘。"""
    output_dir = Path(output_dir)
    now = datetime.now(timezone.utc)
    ca_key = _new_key()
    ca_name = _name("Engraving Demo Test CA")
    ca_cert = (
        x509.CertificateBuilder()
        .subject_name(ca_name)
        .issuer_name(ca_name)
        .public_key(ca_key.public_key())
        .serial_number(x509.random_serial_number())
        .not_valid_before(now - timedelta(minutes=5))
        .not_valid_after(now + timedelta(days=365))
        .add_extension(x509.BasicConstraints(ca=True, path_length=0), critical=True)
        .add_extension(x509.KeyUsage(
            digital_signature=False, content_commitment=False,
            key_encipherment=False, data_encipherment=False, key_agreement=False,
            key_cert_sign=True, crl_sign=True, encipher_only=False, decipher_only=False,
        ), critical=True)
        .add_extension(x509.SubjectKeyIdentifier.from_public_key(ca_key.public_key()), False)
        .sign(ca_key, hashes.SHA256())
    )

    def issue(common_name, purpose, alternative_names=None):
        key = _new_key()
        builder = (
            x509.CertificateBuilder()
            .subject_name(_name(common_name))
            .issuer_name(ca_name)
            .public_key(key.public_key())
            .serial_number(x509.random_serial_number())
            .not_valid_before(now - timedelta(minutes=5))
            .not_valid_after(now + timedelta(days=30))
            .add_extension(x509.BasicConstraints(ca=False, path_length=None), True)
            .add_extension(x509.KeyUsage(
                digital_signature=True, content_commitment=False,
                key_encipherment=True, data_encipherment=False, key_agreement=False,
                key_cert_sign=False, crl_sign=False, encipher_only=False, decipher_only=False,
            ), True)
            .add_extension(x509.ExtendedKeyUsage([purpose]), False)
            .add_extension(x509.SubjectKeyIdentifier.from_public_key(key.public_key()), False)
            .add_extension(x509.AuthorityKeyIdentifier.from_issuer_public_key(ca_key.public_key()), False)
        )
        if alternative_names:
            builder = builder.add_extension(x509.SubjectAlternativeName(alternative_names), False)
        return key, builder.sign(ca_key, hashes.SHA256())

    names = [x509.DNSName(server_name)]
    if server_name == "localhost":
        names.extend([
            x509.IPAddress(ipaddress.ip_address("127.0.0.1")),
            x509.IPAddress(ipaddress.ip_address("::1")),
        ])
    server_key, server_cert = issue(server_name, ExtendedKeyUsageOID.SERVER_AUTH, names)
    client_key, client_cert = issue("engraving-demo-client", ExtendedKeyUsageOID.CLIENT_AUTH)

    # 只有全部材料准备就绪后才创建目录；已存在的目录（即使为空）也不覆盖。
    output_dir.mkdir(parents=True, exist_ok=False)
    _write_new(output_dir / "ca.crt", ca_cert.public_bytes(serialization.Encoding.PEM))
    for label, key, cert in (
        ("server", server_key, server_cert), ("client", client_key, client_cert)
    ):
        _write_new(
            output_dir / (label + ".key"),
            key.private_bytes(
                serialization.Encoding.PEM,
                serialization.PrivateFormat.PKCS8,
                serialization.NoEncryption(),
            ),
            private=True,
        )
        _write_new(output_dir / (label + ".crt"), cert.public_bytes(serialization.Encoding.PEM))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output-dir", type=Path, default=BASE_DIR / "certs")
    parser.add_argument(
        "--server-name", default="localhost",
        help="服务端 DNS SAN；默认同时包含 127.0.0.1 和 ::1，其他名称用于名称不匹配测试",
    )
    args = parser.parse_args()
    try:
        create_certificates(args.output_dir, args.server_name)
    except (OSError, ValueError) as error:
        print("证书生成失败（不会覆盖已有目录）：{}".format(error), file=sys.stderr)
        return 1
    print("测试证书已生成到 {}，叶证书有效期 30 天。".format(args.output_dir))
    print("仅限 Demo。私钥未加密；Windows 上请限制目录 ACL，不要提交证书目录。")
    return 0


if __name__ == "__main__":
    sys.exit(main())
