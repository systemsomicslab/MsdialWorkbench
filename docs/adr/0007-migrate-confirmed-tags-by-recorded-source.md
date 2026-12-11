# Migrate Confirmed tags by recorded source

Earlier MS-DIAL versions used Confirmed for both human review and the automated lipid retention-time check. When opening an existing result, move a Confirmed tag to Lipid RT check passed when its recorded source identifies that check, and carry over the source. Keep Confirmed tags with an empty source, which is how earlier versions stored manual confirmation.
