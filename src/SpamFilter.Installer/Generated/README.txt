build\build.ps1 writes Signing.wxi here. It defines ManifestPublicKey (the RSA public key of the certificate used to
sign the VSTO manifests) for the VSTO inclusion-list entry. The file is generated per build and is not committed.
