#!/bin/sh
set -eu
until temporal operator cluster health; do sleep 1; done
temporal operator namespace describe -n default || temporal operator namespace create -n default --retention 7d
# The other services learn about a new namespace with a delay.
until temporal workflow count -n default; do sleep 1; done
