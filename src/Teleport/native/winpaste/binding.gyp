{
  "targets": [
    {
      "target_name": "winpaste",
      "sources": ["src/winpaste.cc"],
      "libraries": ["-lole32", "-loleaut32", "-luuid", "-lshlwapi", "-lshell32", "-luser32", "-ladvapi32"]
    }
  ]
}
