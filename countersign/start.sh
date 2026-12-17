#!/bin/sh
# Runs the practice bench box beside the server, so a hosted demo needs only one machine.
# In a lab the box is a separate computer on the bench.
(
  while true; do
    dotnet /app/box/Countersign.Box.dll --urls http://127.0.0.1:5201 --ServerUrl "http://127.0.0.1:$PORT"
    echo "The bench box stopped. Starting it again."
    sleep 2
  done
) &
exec dotnet /app/server/Countersign.Server.dll --urls "http://0.0.0.0:$PORT"
