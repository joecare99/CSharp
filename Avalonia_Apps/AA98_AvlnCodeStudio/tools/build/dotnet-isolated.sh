#!/usr/bin/env bash
set -euo pipefail

if (($# == 0)); then
  echo "Usage: bash tools/build/dotnet-isolated.sh <build|test|run|restore|publish|msbuild> [dotnet arguments...]" >&2
  exit 2
fi

command_name="$1"
shift
case "$command_name" in
  build|test|run|restore|publish|msbuild) ;;
  *)
    echo "Unsupported dotnet command: $command_name" >&2
    exit 2
    ;;
esac

custom_root=false
root_pattern='(^|[;:])hostartifactroot[[:space:]]*='
for argument in "$@"; do
  if [[ "${argument,,}" == *customafterdirectorybuildprops* ]]; then
    echo "CustomAfterDirectoryBuildProps is reserved by the isolation wrapper." >&2
    exit 2
  fi
  if [[ "${argument,,}" =~ $root_pattern ]]; then
    custom_root=true
  fi
done

script_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)"
repo_root="$(cd -- "$script_dir/../.." && pwd -P)"
properties=()
if [[ "$custom_root" == false ]]; then
  workspace_parent="$(cd -- "$repo_root/../.." && pwd -P)"
  properties+=("-p:HostArtifactRoot=" "-p:HostOutputRoot=$workspace_parent/bin/linux"
               "-p:HostIntermediateRoot=$workspace_parent/obj.net/linux")
fi

exec dotnet "$command_name" "${properties[@]}" \
  "-p:CustomAfterDirectoryBuildProps=$script_dir/IsolatedArtifacts.props" "$@"
