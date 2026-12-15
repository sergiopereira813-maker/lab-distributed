#!/bin/bash
dotnet-ef dbcontext scaffold \
  "Server=localhost,1433;Database=LabDistributed;User Id=sa;Password=SuaSenhaForte!123;TrustServerCertificate=True;" \
  Microsoft.EntityFrameworkCore.SqlServer \
  -o Models \
  -c LabDbContext
