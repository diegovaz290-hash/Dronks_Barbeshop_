-- Atualiza a regra para permitir barbeiros diferentes no mesmo horário.
-- Em agendamentos antigos com BarberId NULL, escolha/atribua um profissional se necessário.
DROP INDEX IF EXISTS "IX_Bookings_Date_Time";
DROP INDEX IF EXISTS "IX_Bookings_Date_Time_ActiveUnique";
CREATE UNIQUE INDEX IF NOT EXISTS "IX_Bookings_Date_Time_Barber_ActiveUnique"
ON "Bookings" ("Date", "Time", "BarberId")
WHERE "Status" <> 'Cancelado' AND "BarberId" IS NOT NULL;
