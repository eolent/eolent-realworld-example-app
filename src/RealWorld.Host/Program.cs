using RealWorld.Host;

// The composition is in RealWorldHost, so the tests build the same host with their own configuration.
var app = RealWorldHost.Build(args);
return await RealWorldHost.RunAsync(app, args);
