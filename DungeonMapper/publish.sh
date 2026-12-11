publish() {
    # compression: the bundled dlls are zipped inside the exe and unpacked into memory at startup
    # trimming: drops framework code the app never calls. json uses source generation (Models/JsonContext.cs) so it survives
    # what trimming keeps whole (the app's code, and what plugins may use) is listed in DungeonMapper.csproj
    # InvariantGlobalization: no culture data (icu), the app has no localized text
    # DebugType=none: no .pdb next to the exe
    dotnet publish -c Release -r "$1" --self-contained true \
        -p:PublishSingleFile=true \
        -p:IncludeNativeLibrariesForSelfExtract=true \
        -p:EnableCompressionInSingleFile=true \
        -p:PublishTrimmed=true \
        -p:InvariantGlobalization=true \
        -p:DebugType=none
}

publish "win-x64"
publish "linux-x64"
