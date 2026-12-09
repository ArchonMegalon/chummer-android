#if DURABILITY_MODEL
return await AfterRunAuthorityHarness.RunDurabilityAsync(args);
#else
return await AfterRunAuthorityHarness.RunAsync();
#endif
