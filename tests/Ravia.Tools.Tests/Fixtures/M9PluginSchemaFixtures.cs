namespace Ravia.Tools.Tests.Fixtures;

internal static class M9PluginSchemaFixtures
{
    public const string NativeScannerManifestJson = """
        {
          "schemaVersion": 1,
          "id": "Acme.BarcodeScanner",
          "version": "2.4.0",
          "kind": "native",
          "raviaVersionRange": ">=0.1.0-alpha.6 <1.0.0",
          "platforms": {
            "windows": {
              "package": "Acme.BarcodeScanner.Windows",
              "version": "2.4.0",
              "rids": ["win-x64", "win-arm64"],
              "nativeAssetKinds": ["dll"],
              "entryPoint": "Acme.Scanner.WindowsScannerPlugin",
              "permissions": ["Camera"],
              "requiredCapabilities": ["scanner.service"],
              "optionalCapabilities": ["scanner.preview"],
              "optionsSchema": "ravia.plugin.options/v1"
            },
            "android": {
              "package": "Acme.BarcodeScanner.Android",
              "version": "2.4.0",
              "rids": ["android-arm64"],
              "minOsVersion": "28.0",
              "nativeAssetKinds": ["aar"],
              "entryPoint": "Acme.Scanner.AndroidScannerPlugin",
              "permissions": ["Camera"],
              "requiredCapabilities": ["scanner.service"],
              "optionalCapabilities": ["scanner.preview"]
            },
            "ios": {
              "package": "Acme.BarcodeScanner.Apple",
              "version": "2.4.0",
              "rids": ["ios-arm64"],
              "minOsVersion": "16.0",
              "nativeAssetKinds": ["xcframework"],
              "entryPoint": "Acme.Scanner.AppleScannerPlugin",
              "permissions": ["Camera"],
              "requiredCapabilities": ["scanner.service"]
            }
          }
        }
        """;

    public const string PortableChartManifestJson = """
        {
          "schemaVersion": 1,
          "id": "Acme.PortableCharts",
          "version": "1.0.0",
          "kind": "portable",
          "raviaVersionRange": ">=0.1.0-alpha.6 <1.0.0"
        }
        """;

    public const string AppConfigMixedJson = """
        {
          "plugins": {
            "Acme.BarcodeScanner": "2.4.0",
            "Acme.OptionalSensor": {
              "version": "1.2.0",
              "optional": true,
              "manualRegistration": true,
              "platforms": ["windows", "android", "linux"],
              "adapters": {
                "linux": {
                  "package": "Community.Acme.Sensor.Linux",
                  "version": "1.1.0",
                  "entryPoint": "Community.Acme.LinuxSensorPlugin"
                }
              }
            }
          }
        }
        """;

    public const string ValidLockInputDigest = "sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    public const string ValidLockJson = """
        {
          "schemaVersion": 1,
          "resolverVersion": "1.0.0",
          "inputDigest": "sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
          "plugins": [
            {
              "id": "Acme.BarcodeScanner",
              "version": "2.4.0",
              "contentHash": "sha256:fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210",
              "manualRegistration": false,
              "adapters": [
                {
                  "os": "windows",
                  "rids": ["win-arm64", "win-x64"],
                  "package": "Acme.BarcodeScanner.Windows",
                  "version": "2.4.0",
                  "entryPoint": "Acme.Scanner.WindowsScannerPlugin",
                  "permissions": ["Camera"],
                  "isOverride": false
                }
              ]
            }
          ]
        }
        """;
}
